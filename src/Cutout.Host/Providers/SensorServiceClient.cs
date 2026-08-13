using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Cutout.Diagnostics;
using Cutout.Interop;

namespace Cutout.Providers;

/// <summary>
/// Client for the elevated sensor service.
///
/// The security-critical step here is <b>verifying the server</b>, not the client. Sensor
/// readings are not secret, so authenticating "which program is asking" protects nothing
/// and is TOCTOU-racy anyway — the pipe DACL already restricts access to the interactive
/// user. The dangerous direction is the reverse: any unelevated process could create a
/// pipe with our name before the service starts and feed the UI fabricated hardware
/// readings, or worse, receive our connection with impersonation rights.
///
/// So: connect with <see cref="TokenImpersonationLevel.Identification"/> so a malicious
/// server cannot impersonate us, then require that the server process runs as LocalSystem
/// before trusting a single byte. An unelevated impostor cannot satisfy that — which is
/// the entire point of the elevation split.
/// </summary>
public sealed class SensorServiceClient : IDisposable
{
    private NamedPipeClientStream? _pipe;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private bool _disposed;
    private bool _warnedNotSystem;

    public bool IsConnected => _pipe?.IsConnected == true;
    public string? ServiceVersion { get; private set; }
    public bool Ring0Usable { get; private set; }

    /// <summary>Why the last connection attempt failed, for the settings UI.</summary>
    public string? LastError { get; private set; }

    /// <summary>
    /// Where the sensor service stands, as something to branch on.
    ///
    /// <see cref="LastError"/> already says all of this in prose, and prose is the wrong
    /// thing for the settings banner to switch on — "install it" and "start it" and
    /// "repair its permissions" are three different pieces of advice, and matching them out
    /// of a sentence would break the moment someone rewrote the sentence.
    /// </summary>
    public SensorServiceState State { get; private set; } = SensorServiceState.Unknown;

    /// <summary>The service is demand-start, so the first connection has to ask for it.</summary>
    private bool _startAttempted;

    /// <summary>Polls since the last time the SCM was asked, for the backoff above.</summary>
    private int _sinceStartAttempt;

    /// <summary>
    /// The last failure already written to the log, so a permanent condition is reported
    /// once rather than once per poll.
    ///
    /// The same latch the squatter warning uses, and for the same reason: "the sensor
    /// service is not installed" is true every second of every session on a machine that
    /// does not have it, and at one line a second that is eighty-odd thousand lines a day
    /// burying everything worth reading.
    /// </summary>
    private string? _loggedError;

    private void LogOnce(string message)
    {
        if (_loggedError == message) return;
        _loggedError = message;
        Log.Debug(message);
    }

    public async Task<bool> TryConnectAsync(CancellationToken ct, int timeoutMs = 1500)
    {
        if (IsConnected) return true;
        Cleanup();

        // Nothing was ever starting the service.
        //
        // It is registered demand-start with a security descriptor widened by the installer
        // to grant START to the interactive user — precisely so the unelevated UI can bring
        // it up without a UAC prompt, which is what makes elevation a one-time install step
        // rather than a prompt on every launch. The client only ever connected to the pipe
        // and reported "not running" when nothing answered, so on a machine with both the
        // PawnIO driver and the service correctly installed, CPU package temperature and
        // motherboard fan RPM stayed missing forever with no way for the user to act on it.
        //
        // Tried again whenever the service is not installed or would not let us start it,
        // rather than exactly once per client lifetime. The client outlives any number of
        // changes to the machine underneath it, and installing the service is now a button
        // in Settings — so "we asked the SCM once, at startup, and it said no" was a state
        // the app could never leave. The user granted UAC, the service appeared, and the
        // panel went on showing blanks until they restarted the whole application.
        //
        // Only for those two states. Once the service exists and is startable, a failure to
        // connect is the service being wedged or its pipe squatted, and hammering the SCM
        // every poll would neither fix that nor be free.
        // Backed off rather than tried on every poll. The provider polls once a second, and
        // on the overwhelmingly common machine — one where the user never installs the
        // service — retrying meant an OpenSCManager and a failed OpenService every second
        // forever, for a feature they declined. The first attempt is still immediate, so the
        // start that matters at launch is unchanged; after that it is every thirtieth poll,
        // which finds a freshly installed service well inside the time the install button
        // spends waiting for exactly that.
        if (!_startAttempted ||
            (State is SensorServiceState.NotInstalled or SensorServiceState.NotPermitted &&
             ++_sinceStartAttempt >= 30))
        {
            _startAttempted = true;
            _sinceStartAttempt = 0;
            if (TryStartService()) await Task.Delay(400, ct).ConfigureAwait(false);
        }

        try
        {
            _pipe = new NamedPipeClientStream(
                serverName: ".",
                pipeName: SensorProtocol.PipeName,
                direction: PipeDirection.InOut,
                options: PipeOptions.Asynchronous,
                // Identification, not Impersonation: the server may learn who we are but
                // must never be able to act as us.
                impersonationLevel: TokenImpersonationLevel.Identification);

            await _pipe.ConnectAsync(timeoutMs, ct).ConfigureAwait(false);

            if (!VerifyServerIsSystem(_pipe))
            {
                LastError = "The sensor pipe is not owned by LocalSystem. Refusing to trust it.";

                // Log once per occurrence, not once per poll. A squatter that stays up
                // would otherwise emit a warning every interval and bury everything else
                // in the log within minutes.
                if (!_warnedNotSystem)
                {
                    _warnedNotSystem = true;
                    Log.Warn($"SECURITY: {LastError} A non-service process may be squatting " +
                             "the pipe name. Ring0 sensors will stay unavailable until this clears.");
                }

                Cleanup();
                return false;
            }

            _warnedNotSystem = false;

            _reader = new StreamReader(_pipe, Encoding.UTF8, false, 4096, leaveOpen: true);
            _writer = new StreamWriter(_pipe, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true };

            var hello = await RequestAsync(new SensorRequest(SensorVerb.Hello), ct).ConfigureAwait(false);
            if (hello is null || !hello.Ok)
            {
                LastError = hello?.Error ?? "The service did not answer the handshake.";
                Cleanup();
                return false;
            }

            if (hello.ProtocolVersion < SensorProtocol.MinimumVersion)
            {
                LastError = $"The sensor service speaks protocol {hello.ProtocolVersion}, " +
                            $"but this build needs at least {SensorProtocol.MinimumVersion}. " +
                            "Updating the service requires administrator rights.";
                Log.Warn(LastError);
                Cleanup();
                return false;
            }

            ServiceVersion = hello.ServiceVersion;
            Ring0Usable = hello.Ring0Usable;
            LastError = null;
            State = SensorServiceState.Answering;

            Log.Info($"Sensor service connected. version={ServiceVersion} ring0={Ring0Usable}");
            return true;
        }
        catch (TimeoutException)
        {
            LastError = "The sensor service is not running.";

            // Only downgrade a state the SCM did not already establish. OpenService knows
            // whether it is installed; a pipe timeout only knows nothing answered.
            if (State is SensorServiceState.Unknown or SensorServiceState.Answering)
                State = SensorServiceState.NotAnswering;

            Cleanup();
            return false;
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            Log.Debug($"Sensor service connect failed: {ex.Message}");
            Cleanup();
            return false;
        }
    }

    /// <summary>
    /// Asks the service control manager to start the sensor service, on demand.
    ///
    /// Requests START and QUERY_STATUS only. SERVICE_ALL_ACCESS would be denied to an
    /// unelevated caller against a descriptor the installer widened for exactly these two,
    /// and that failure would read as "no permission" rather than "wrong request".
    ///
    /// Every failure here is expected on some machine — the service is optional, and a user
    /// who never installed it is not in an error state. So this reports through
    /// <see cref="LastError"/> and logs at Debug rather than raising anything.
    /// </summary>
    private bool TryStartService()
    {
        var scm = NativeMethods.OpenSCManager(null, null, Win32.SC_MANAGER_CONNECT);
        if (scm == 0)
        {
            Log.Debug("Could not open the service control manager; the sensor service stays down.");
            return false;
        }

        nint service = 0;
        try
        {
            service = NativeMethods.OpenService(
                scm, SensorProtocol.ServiceName, Win32.SERVICE_START | Win32.SERVICE_QUERY_STATUS);

            if (service == 0)
            {
                var error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
                LastError = error switch
                {
                    Win32.ERROR_SERVICE_DOES_NOT_EXIST =>
                        "The sensor service is not installed. CPU package temperature and " +
                        "motherboard fans need it; everything else works without it.",
                    Win32.ERROR_ACCESS_DENIED =>
                        "The sensor service is installed but this account may not start it. " +
                        "Reinstalling the service repairs its permissions.",
                    _ => $"The sensor service could not be opened (error {error})."
                };

                State = error switch
                {
                    Win32.ERROR_SERVICE_DOES_NOT_EXIST => SensorServiceState.NotInstalled,
                    Win32.ERROR_ACCESS_DENIED => SensorServiceState.NotPermitted,
                    _ => SensorServiceState.NotAnswering
                };

                LogOnce($"OpenService failed: {LastError}");
                return false;
            }

            if (NativeMethods.StartService(service, 0, 0))
            {
                Log.Info("Sensor service started on demand.");
                _loggedError = null;   // whatever was wrong no longer is; say so if it returns
                return true;
            }

            var startError = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
            if (startError == Win32.ERROR_SERVICE_ALREADY_RUNNING) return true;

            LastError = $"The sensor service would not start (error {startError}).";
            State = SensorServiceState.NotAnswering;
            LogOnce(LastError);
            return false;
        }
        finally
        {
            if (service != 0) NativeMethods.CloseServiceHandle(service);
            NativeMethods.CloseServiceHandle(scm);
        }
    }

    /// <summary>
    /// Confirms the pipe server process is LocalSystem (S-1-5-18).
    ///
    /// Uses the pipe's own security information rather than resolving a PID, because a
    /// PID can be recycled between the lookup and the check.
    /// </summary>
    private static bool VerifyServerIsSystem(NamedPipeClientStream pipe)
    {
        try
        {
            // GetImpersonationUserName is not available client-side; the owner of the
            // pipe object is the reliable signal available to a client.
            var security = pipe.GetAccessControl();
            var owner = security.GetOwner(typeof(SecurityIdentifier)) as SecurityIdentifier;

            if (owner is null)
            {
                Log.Warn("Sensor pipe has no resolvable owner.");
                return false;
            }

            var isSystem = owner.IsWellKnown(WellKnownSidType.LocalSystemSid);
            var isAdmins = owner.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid);

            if (!isSystem && !isAdmins)
                Log.Warn($"Sensor pipe owner is {owner.Value}, expected LocalSystem.");

            // Administrators is accepted because a service installed by an admin may have
            // its objects owned by the Administrators group rather than SYSTEM. Neither
            // can be obtained by an unelevated impostor, which is the property that matters.
            return isSystem || isAdmins;
        }
        catch (Exception ex)
        {
            Log.Warn($"Could not verify the sensor pipe owner, refusing to trust it: {ex.Message}");
            return false;
        }
    }

    public async Task<SensorResponse?> RequestAsync(SensorRequest request, CancellationToken ct)
    {
        if (_writer is null || _reader is null) return null;

        try
        {
            await _writer.WriteLineAsync(JsonSerializer.Serialize(request, SensorProtocol.Json))
                .ConfigureAwait(false);

            var line = await _reader.ReadLineAsync(ct).ConfigureAwait(false);
            if (line is null)
            {
                LastError = "The sensor service closed the connection.";
                Cleanup();
                return null;
            }

            if (line.Length > SensorProtocol.MaxMessageBytes)
            {
                LastError = "The sensor service sent an oversized message.";
                Cleanup();
                return null;
            }

            return JsonSerializer.Deserialize<SensorResponse>(line, SensorProtocol.Json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LastError = ex.Message;
            Log.Debug($"Sensor service request failed: {ex.Message}");
            Cleanup();
            return null;
        }
    }

    private void Cleanup()
    {
        try { _writer?.Dispose(); } catch { /* closing */ }
        try { _reader?.Dispose(); } catch { /* closing */ }
        try { _pipe?.Dispose(); } catch { /* closing */ }
        _writer = null;
        _reader = null;
        _pipe = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Cleanup();
    }
}
