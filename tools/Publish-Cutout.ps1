<#
.SYNOPSIS
    Produces a complete, self-contained Cutout distribution.

.DESCRIPTION
    Publishes both the UI host and the sensor service into one folder, alongside the
    service installer and a README. The result runs on a clean Windows 10 21H2+ / 11 x64
    machine with no .NET installed: copy the folder anywhere and run Cutout.exe.

    Self-contained is deliberate. This is a desktop utility for people who want a system
    panel, and "install the .NET desktop runtime first" is an install failure for most of
    them. Trimming stays off: WPF does not support it, and LibreHardwareMonitorLib reaches
    vendor GPU APIs reflectively, so a trimmed build would silently lose exactly the
    sensors that make the driverless tier worth having.

    This is not an MSI. It is a folder you can zip. Installing the optional sensor service
    is a separate, explicitly elevated step, because everything else here runs unelevated
    by design (docs/decisions/0002-elevation-split.md).

.PARAMETER Output
    Destination folder. Defaults to dist\Cutout.

.PARAMETER SkipService
    Publish only the UI host. The panel is fully functional without the service; it just
    cannot read CPU package temperature or motherboard fans.
#>
[CmdletBinding()]
param(
    [string] $Output = "dist\Cutout",
    [switch] $SkipService
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    # A running service locks its own binary, so republishing over a live install fails
    # with an opaque access-denied. Stop it first; the service SD grants stop to
    # interactive users precisely so this needs no elevation.
    $svc = Get-Service CutoutSensors -ErrorAction SilentlyContinue
    $restartService = $false
    if ($svc -and $svc.Status -ne 'Stopped') {
        Write-Host "Stopping CutoutSensors so its binary can be replaced..."
        try {
            Stop-Service CutoutSensors -Force -ErrorAction Stop
            $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(20))
            $restartService = $true
        }
        catch {
            throw "CutoutSensors is running and could not be stopped ($($_.Exception.Message)). " +
                  "If it was installed before the service permissions were widened, re-run " +
                  "Install-SensorService.ps1 elevated once, or stop it from an elevated prompt."
        }
    }

    if (Test-Path $Output) {
        Write-Host "Cleaning $Output..."
        Remove-Item $Output -Recurse -Force
    }

    Write-Host "Publishing the UI host (self-contained, x64)..."
    & dotnet publish "src\Cutout.Host\Cutout.Host.csproj" `
        -c Release -p:PublishSelfContained=true -o $Output --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "Publishing Cutout.Host failed." }

    if (-not $SkipService) {
        Write-Host "Publishing the sensor service..."
        & dotnet publish "src\Cutout.SensorService\Cutout.SensorService.csproj" `
            -c Release -p:PublishSelfContained=true -o $Output --nologo -v quiet
        if ($LASTEXITCODE -ne 0) { throw "Publishing Cutout.SensorService failed." }

        Copy-Item "tools\Install-SensorService.ps1" -Destination $Output -Force
    }

    # A distribution should explain itself without the repository.
    $readme = @"
Cutout
======

Run Cutout.exe. It reserves a strip of your screen and fills it with live system
data. No installation and no administrator rights are required, and no .NET runtime
needs to be installed -- everything is in this folder.

Exit through the tray icon. That is what releases the reserved screen space; killing
the process works too, but exiting cleanly is instant.

Settings: tray icon, or double-click it.

Optional: CPU package temperature
---------------------------------
GPU temperature, load, VRAM, fan and power all work out of the box with no driver.
CPU package temperature and motherboard fan RPM need kernel-level access, which this
app deliberately does not have -- it renders user-authored content and must never run
elevated. Those sensors come from a small background service instead.

To enable them, once, from an elevated PowerShell in this folder:

    .\Install-SensorService.ps1 -Path .

You will be prompted for administrator rights exactly once. After that the panel
starts the service on demand with no further prompts. To remove it:

    .\Install-SensorService.ps1 -Uninstall

Troubleshooting
---------------
    Cutout.exe --diagnostics   monitor topology, DPI, work areas, reserved edges
    Cutout.exe --sensors       every hardware sensor readable as you, right now

Logs: %AppData%\Cutout\logs   Config: %AppData%\Cutout\config.json
Delete the config to start over from defaults.
"@
    Set-Content -Path (Join-Path $Output "README.txt") -Value $readme -Encoding UTF8

    if ($restartService) {
        Write-Host "Restarting CutoutSensors..."
        try { Start-Service CutoutSensors -ErrorAction Stop }
        catch { Write-Warning "Could not restart CutoutSensors: $($_.Exception.Message)" }
    }

    $files = Get-ChildItem $Output -Recurse -File
    $sizeMb = ($files | Measure-Object Length -Sum).Sum / 1MB

    Write-Host ""
    Write-Host ("Published to {0}" -f (Resolve-Path $Output)) -ForegroundColor Green
    Write-Host ("  {0} files, {1:N0} MB" -f $files.Count, $sizeMb)

    foreach ($required in @('Cutout.exe', 'README.txt')) {
        $present = Test-Path (Join-Path $Output $required)
        Write-Host ("  {0,-28} {1}" -f $required, $(if ($present) { "ok" } else { "MISSING" })) `
            -ForegroundColor $(if ($present) { 'Green' } else { 'Red' })
    }
    if (-not $SkipService) {
        foreach ($required in @('Cutout.SensorService.exe', 'Install-SensorService.ps1')) {
            $present = Test-Path (Join-Path $Output $required)
            Write-Host ("  {0,-28} {1}" -f $required, $(if ($present) { "ok" } else { "MISSING" })) `
                -ForegroundColor $(if ($present) { 'Green' } else { 'Red' })
        }
    }
}
finally {
    Pop-Location
}
