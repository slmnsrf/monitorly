using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Cutout.Providers;
using Microsoft.Extensions.Logging;

namespace Cutout.SensorService;

/// <summary>
/// Named pipe server, running as LocalSystem.
///
/// This is a privilege boundary, so the details below are requirements rather than
/// preferences:
///
/// <list type="bullet">
/// <item>An explicit DACL, not the default. SYSTEM and Administrators get full control;
/// interactive users get read/write but <b>not</b> CreateNewInstance, so a client cannot
/// add an instance of our pipe and impersonate the server for the next connection.</item>
/// <item>No ACE for Network or Anonymous. Named pipes are reachable remotely over SMB by
/// default, and nothing here should ever be served across a network.</item>
/// <item><c>FirstPipeInstance</c> on the first instance. If the name already exists,
/// something else claimed it — the service logs loudly and refuses rather than
/// coexisting with an impostor.</item>
/// <item>Never impersonate the client. Reads run as SYSTEM against hardware and take no
/// client-supplied path, so there is nothing to impersonate for.</item>
/// </list>
/// </summary>
public sealed class SensorPipeServer : IAsyncDisposable
{
    private readonly ILogger<SensorPipeServer> _log;
    private readonly SensorReader _reader;
    private readonly CancellationTokenSource _cts = new();
    private Task? _acceptLoop;
    private bool _firstInstanceClaimed;

    public SensorPipeServer(ILogger<SensorPipeServer> log, SensorReader reader)
    {
        _log = log;
        _reader = reader;
    }

    public void Start() => _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token));

    private static PipeSecurity BuildSecurity()
    {
        var security = new PipeSecurity();

        var system = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var interactive = new SecurityIdentifier(WellKnownSidType.InteractiveSid, null);

        // The owner is deliberately NOT set explicitly. Assigning SYSTEM as owner needs
        // SeRestorePrivilege, and the attempt fails at CreateNamedPipe rather than at
        // SetOwner, so it cannot be caught locally. It is also unnecessary: an object's
        // owner defaults to its creator, so a real service running as LocalSystem
        // produces a SYSTEM-owned pipe automatically, while a developer console run
        // produces a user-owned one that the client correctly refuses to trust.
        security.AddAccessRule(new PipeAccessRule(system, PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(admins, PipeAccessRights.FullControl, AccessControlType.Allow));

        // Read, Write and Synchronize — deliberately without CreateNewInstance.
        security.AddAccessRule(new PipeAccessRule(
            interactive,
            PipeAccessRights.ReadWrite | PipeAccessRights.Synchronize,
            AccessControlType.Allow));

        return security;
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? pipe = null;
            try
            {
                var options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly switch
                {
                    // CurrentUserOnly would restrict to SYSTEM only and lock out the
                    // interactive user, so it is explicitly not used; the DACL does the work.
                    _ => PipeOptions.Asynchronous
                };

                if (!_firstInstanceClaimed) options |= PipeOptions.FirstPipeInstance;

                pipe = NamedPipeServerStreamAcl.Create(
                    pipeName: SensorProtocol.PipeName,
                    direction: PipeDirection.InOut,
                    maxNumberOfServerInstances: 8,
                    transmissionMode: PipeTransmissionMode.Byte,
                    options: options,
                    inBufferSize: 4096,
                    outBufferSize: 64 * 1024,
                    pipeSecurity: BuildSecurity());

                _firstInstanceClaimed = true;

                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
                _ = ServeAsync(pipe, ct);   // one connection per client, served concurrently
                pipe = null;                // ownership transferred
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (UnauthorizedAccessException ex) when (!_firstInstanceClaimed)
            {
                // FirstPipeInstance surfaces a name collision as an access denial. This
                // is the squatting case and the service must refuse rather than coexist:
                // if something else already owns the name, clients may be talking to it.
                _log.LogCritical(
                    "The pipe name '{Pipe}' is already in use. Another process holds it; refusing " +
                    "to serve sensor data. {Message}", SensorProtocol.PipeName, ex.Message);
                break;
            }
            catch (IOException ex) when (!_firstInstanceClaimed)
            {
                _log.LogCritical(
                    "Could not create the sensor pipe '{Pipe}': {Message}",
                    SensorProtocol.PipeName, ex.Message);
                break;
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Pipe accept failed; retrying shortly.");
                try { await Task.Delay(2000, ct).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
            finally
            {
                pipe?.Dispose();
            }
        }
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        using var _ = pipe;
        try
        {
            using var reader = new StreamReader(pipe, Encoding.UTF8, false, 4096, leaveOpen: true);
            await using var writer = new StreamWriter(pipe, new UTF8Encoding(false), 4096, leaveOpen: true)
            {
                AutoFlush = true
            };

            while (!ct.IsCancellationRequested && pipe.IsConnected)
            {
                var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (line is null) break;

                if (line.Length > SensorProtocol.MaxMessageBytes)
                {
                    _log.LogWarning("Oversized request dropped and connection closed.");
                    break;
                }

                var response = Handle(line);
                await writer.WriteLineAsync(JsonSerializer.Serialize(response, SensorProtocol.Json))
                    .ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { /* shutting down */ }
        catch (IOException) { /* client vanished; normal */ }
        catch (Exception ex)
        {
            _log.LogError(ex, "Error serving a sensor client.");
        }
    }

    private SensorResponse Handle(string line)
    {
        SensorRequest? request;
        try
        {
            request = JsonSerializer.Deserialize<SensorRequest>(line, SensorProtocol.Json);
        }
        catch (JsonException)
        {
            return new SensorResponse(false, "Malformed request.");
        }

        if (request is null) return new SensorResponse(false, "Empty request.");

        if (request.ProtocolVersion < SensorProtocol.MinimumVersion)
            return new SensorResponse(false,
                $"Client protocol {request.ProtocolVersion} is older than the minimum " +
                $"{SensorProtocol.MinimumVersion} this service supports.");

        // Closed verb set. Anything not enumerated here is refused outright; there is no
        // path from a client message to a driver address, port or module.
        return request.Verb switch
        {
            SensorVerb.Hello => new SensorResponse(
                true,
                ServiceVersion: typeof(SensorPipeServer).Assembly.GetName().Version?.ToString(),
                Ring0Usable: _reader.Ring0Usable),

            SensorVerb.Enumerate => new SensorResponse(true, Sensors: _reader.Describe()),

            SensorVerb.ReadAll => new SensorResponse(true, Values: _reader.ReadAll()),

            _ => new SensorResponse(false, $"Unsupported verb '{request.Verb}'.")
        };
    }

    public async ValueTask DisposeAsync()
    {
        await _cts.CancelAsync();
        if (_acceptLoop is not null)
        {
            try { await _acceptLoop.WaitAsync(TimeSpan.FromSeconds(3)); }
            catch (Exception) { /* shutting down */ }
        }
        _cts.Dispose();
    }
}
