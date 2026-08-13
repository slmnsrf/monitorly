using Cutout.SensorService;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.WindowsServices;
using Microsoft.Extensions.Logging;

// Cutout sensor service.
//
// Runs as LocalSystem so it can open the PawnIO device for ring0 reads. It exists only
// because the UI host must never elevate: the UI renders user-authored HTML and JS, and
// putting downloaded content in an elevated process is not a tradeoff worth making
// (ADR 0002). Everything privileged lives here, behind a closed, read-only pipe verb set.
//
// Runs equally as a console app for development — `dotnet run` and it serves the same
// pipe, which is how the client path can be exercised without installing anything.

// --register / --unregister, handled before anything else is constructed. Registering the
// service is the one privileged step Monitorly needs, and this is where it lives so that the
// UI never has a reason to elevate. Returns null for a normal start.
if (ServiceRegistration.Run(args) is { } exitCode) return exitCode;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddWindowsService(options => options.ServiceName = "CutoutSensors");
builder.Services.AddSingleton<SensorReader>();
builder.Services.AddSingleton<SensorPipeServer>();
builder.Services.AddHostedService<SensorWorker>();

builder.Logging.AddEventLog(settings =>
{
    if (WindowsServiceHelpers.IsWindowsService()) settings.SourceName = "Cutout Sensors";
});

var host = builder.Build();
await host.RunAsync();
return 0;

namespace Cutout.SensorService
{
    /// <summary>
    /// Lifetime shim. The pipe server owns its own accept loop, so this only starts and
    /// stops it — deliberately thin, because anything that blocks here delays the SCM
    /// start acknowledgement and Windows will mark the service as failed to start.
    /// </summary>
    public sealed class SensorWorker : BackgroundService
    {
        private readonly SensorPipeServer _server;
        private readonly ILogger<SensorWorker> _log;

        public SensorWorker(SensorPipeServer server, ILogger<SensorWorker> log)
        {
            _server = server;
            _log = log;
        }

        protected override Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _log.LogInformation("Cutout sensor service starting. Pipe: {Pipe}",
                Cutout.Providers.SensorProtocol.PipeName);
            _server.Start();
            return Task.CompletedTask;
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            await _server.DisposeAsync();
            await base.StopAsync(cancellationToken);
        }
    }
}
