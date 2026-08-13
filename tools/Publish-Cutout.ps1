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

    The folder alone is a valid distribution -- zip it and it works. Pass -Msi to also
    produce a Windows Installer package from the same output, so the two can never drift.

    Installing the optional sensor service is a separate, explicitly elevated step, and
    the MSI deliberately does not do it: putting a LocalSystem process on someone's
    machine should never be a silent side effect of installing a desktop panel

.PARAMETER Output
    Destination folder. Defaults to dist\Cutout.

.PARAMETER SkipService
    Publish only the UI host. The panel is fully functional without the service; it just
    cannot read CPU package temperature or motherboard fans.

.PARAMETER Msi
    Also build dist\Cutout-1.0.0-x64.msi. Needs the WiX 5 dotnet tool.

.EXAMPLE
    .\Publish-Cutout.ps1 -Msi
#>
[CmdletBinding()]
param(
    [string] $Output = "dist\Cutout",
    [switch] $SkipService,
    [switch] $Msi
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

        # Stop-Service returns once the SCM accepts the stop, not once the process has
        # exited and released its file handles. Wait for the process to actually go, then
        # retry: antivirus and the search indexer also hold briefly-opened handles.
        for ($i = 1; $i -le 10; $i++) {
            if (-not (Get-Process Cutout.SensorService -ErrorAction SilentlyContinue)) {
                try { Remove-Item $Output -Recurse -Force -ErrorAction Stop; break }
                catch { if ($i -eq 10) { throw } }
            }
            Start-Sleep -Milliseconds 500
        }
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

To enable them: open Settings and press "Install sensor service" in the banner at the
top. Windows asks for administrator once, and the panel starts the service on demand
from then on with no further prompts.

The same thing from an elevated PowerShell in this folder, if you prefer:

    & ".\Cutout.SensorService.exe" --register

To remove it:

    & ".\Cutout.SensorService.exe" --unregister

These sensors also need the PawnIO driver (https://pawnio.eu). The banner in Settings
says so if it is missing.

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

# ------------------------------------------------------------------------------ MSI

# Requires the WiX 5 dotnet tool:  dotnet tool install --global wix --version 5.0.2
# WiX 7 is deliberately not used: it requires accepting a paid Open Source Maintenance
# Fee EULA, which is not something a build script should agree to on anyone's behalf.
if ($Msi) {
    $wix = Get-Command wix -ErrorAction SilentlyContinue
    if (-not $wix) { throw "wix not found. Install it: dotnet tool install --global wix --version 5.0.2" }

    # Absolute paths: this block sits outside the Push-Location above, so relative paths
    # would resolve against the caller's working directory rather than the repo.
    $wxs = Join-Path $root "installer\Cutout.wxs"
    $msiPath = Join-Path $root "dist\Cutout-1.0.0-x64.msi"

    Write-Host "Building $msiPath..."

    # From the installer folder, because WiX resolves a SourceFile inside the .wxs against
    # the *working directory* and not against the .wxs that contains it. Passing an absolute
    # path to the .wxs is not enough — every "..\dist\Cutout\**" and "..\src\...\monitorly.ico"
    # in it then points one level above wherever the caller happened to be standing, and the
    # error names the icon rather than the working directory, which is a long way from the
    # cause.
    Push-Location (Split-Path $wxs -Parent)
    try {
        & wix build $wxs -arch x64 -o $msiPath
        if ($LASTEXITCODE -ne 0) { throw "wix build failed." }
    }
    finally { Pop-Location }

    $size = (Get-Item $msiPath).Length / 1MB
    Write-Host ("  {0}  {1:N1} MB" -f (Split-Path $msiPath -Leaf), $size) -ForegroundColor Green
    Write-Host "  Installs per-machine to Program Files. The app itself still runs unelevated."
    Write-Host "  The sensor service is NOT registered by the MSI; that stays an explicit opt-in."
}
