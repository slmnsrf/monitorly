<#
.SYNOPSIS
    Registers or removes the Cutout sensor service.

.DESCRIPTION
    The sensor service runs as LocalSystem so it can open the PawnIO device and read
    ring0 sensors -- CPU package temperature, motherboard fan RPM, voltages. The Cutout
    UI never elevates, because it renders user-authored HTML and JavaScript, so anything
    privileged lives here instead (docs/decisions/0002-elevation-split.md).

    The service is registered demand-start, and its security descriptor is widened just
    enough that the unelevated UI can start it on demand without a UAC prompt. That is
    the whole point: elevation is required once, at install, and never again.

.PARAMETER Path
    Folder containing Cutout.SensorService.exe. Defaults to the published output.

.PARAMETER Uninstall
    Stop and remove the service.

.EXAMPLE
    # From an elevated PowerShell:
    .\Install-SensorService.ps1 -Path C:\Program` Files\Cutout

.EXAMPLE
    .\Install-SensorService.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [string] $Path,
    [switch] $Uninstall
)

$ErrorActionPreference = 'Stop'
$ServiceName = 'CutoutSensors'
$DisplayName = 'Cutout Sensors'

function Assert-Elevated {
    $identity  = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
        throw "This script must run elevated. Registering a service requires administrator rights -- " +
              "which is exactly why the Cutout UI does not, and never will, run elevated itself."
    }
}

function Get-Service-Safe {
    Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
}

Assert-Elevated

# ---------------------------------------------------------------------- uninstall

if ($Uninstall) {
    $svc = Get-Service-Safe
    if (-not $svc) { Write-Host "'$ServiceName' is not registered. Nothing to do."; return }

    if ($svc.Status -ne 'Stopped') {
        Write-Host "Stopping $ServiceName..."
        Stop-Service -Name $ServiceName -Force
        $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(20))
    }

    Write-Host "Removing $ServiceName..."
    & sc.exe delete $ServiceName | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe delete failed with exit code $LASTEXITCODE." }

    Write-Host "Removed."
    Write-Host ""
    Write-Host "PawnIO was deliberately NOT removed. It is a shared kernel driver that" -ForegroundColor Yellow
    Write-Host "LibreHardwareMonitor, FanControl and other tools also install and depend on." -ForegroundColor Yellow
    Write-Host "Uninstall it from Apps & Features only if nothing else on this machine needs it." -ForegroundColor Yellow
    return
}

# ------------------------------------------------------------------------ install

if (-not $Path) {
    $Path = Join-Path (Split-Path $PSScriptRoot -Parent) 'dist\Cutout'
}

$exe = Join-Path $Path 'Cutout.SensorService.exe'
if (-not (Test-Path $exe)) {
    throw "Could not find Cutout.SensorService.exe under '$Path'. " +
          "Publish first: dotnet publish src\Cutout.SensorService\Cutout.SensorService.csproj " +
          "-c Release -p:PublishSelfContained=true -o dist\Cutout"
}

if (Get-Service-Safe) {
    Write-Host "'$ServiceName' already exists; removing it first so the binary path is refreshed."
    & "$PSCommandPath" -Uninstall
    Start-Sleep -Seconds 2
}

Write-Host "Registering $ServiceName..."

# start= demand, not auto. The panel starts the service when a user actually binds a
# ring0 sensor; a SYSTEM process polling SMBus around the clock for a UI that may not be
# running is a defect, not a feature.
& sc.exe create $ServiceName `
    binPath= "`"$exe`"" `
    DisplayName= "$DisplayName" `
    start= demand `
    obj= LocalSystem | Out-Null
if ($LASTEXITCODE -ne 0) { throw "sc.exe create failed with exit code $LASTEXITCODE." }

& sc.exe description $ServiceName `
    "Provides kernel-level hardware sensor readings (CPU package temperature, motherboard fans) to Cutout. Cutout's user interface runs unelevated and cannot read these itself." | Out-Null

# Restart twice with backoff, then stop trying. LibreHardwareMonitorLib can wedge inside
# SuperIO or SMBus reads; an infinite restart loop against wedged hardware helps nobody.
& sc.exe failure $ServiceName reset= 300 actions= restart/5000/restart/30000/none/0 | Out-Null

# ------------------------------------------------------------------ security descriptor
#
# The default service SD does not let a normal user start a service. Without widening it,
# demand-start would require elevation every single time, defeating the design.
#
# Grants Interactive Users:
#   CC SERVICE_QUERY_CONFIG   LC SERVICE_QUERY_STATUS   SW SERVICE_ENUMERATE_DEPENDENTS
#   RP SERVICE_START          WP SERVICE_STOP           LO SERVICE_INTERROGATE
#   RC READ_CONTROL
#
# Stop is granted, after initially withholding it. The reasoning for withholding was
# "do not let a user stop it out from under another session", which does not survive
# contact with reality: this is a single-user desktop utility, a user who can start a
# service should be able to stop it, and the service holds a kernel driver handle that
# contends a global ISA-bus mutex with other monitoring tools -- so being unable to stop
# it is a real problem, not a theoretical one. It also made the app impossible to update
# without elevation, because the running service locks its own binary.
#
# Still NOT granted: DT (SERVICE_PAUSE_CONTINUE), and WD/WO (change DACL/owner). Being
# able to rewrite the service's permissions would make every restriction above advisory.
$sddl = 'D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)' +      # LocalSystem: full
        '(A;;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;BA)' + # Administrators: full, including delete
        '(A;;CCLCSWRPWPLORC;;;IU)' +             # Interactive users: query, start, stop
        '(A;;CCLCSWLOCRRC;;;SU)' +               # Service accounts: query only
        'S:(AU;FA;CCDCLCSWRPWPDTLOCRSDRCWDWO;;;WD)'  # audit failures

& sc.exe sdset $ServiceName $sddl | Out-Null
if ($LASTEXITCODE -ne 0) { throw "sc.exe sdset failed with exit code $LASTEXITCODE." }

Write-Host ""
Write-Host "Registered '$ServiceName' (demand-start, LocalSystem)." -ForegroundColor Green
Write-Host "Cutout can now start it without prompting for elevation again."
Write-Host ""

# --------------------------------------------------------------------------- PawnIO

$pawnio = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\*' `
    -ErrorAction SilentlyContinue | Where-Object { $_.DisplayName -like 'PawnIO*' }

if ($pawnio) {
    Write-Host "PawnIO is installed ($($pawnio.DisplayVersion)). Ring0 sensors should work." -ForegroundColor Green
} else {
    Write-Host "PawnIO is NOT installed." -ForegroundColor Yellow
    Write-Host "The service will run, but CPU package temperature and motherboard fan RPM"
    Write-Host "will be unavailable until it is. Install version 2.2.0 or newer from"
    Write-Host "https://pawnio.eu - do not bundle an older build; installer 2.1.0 is reported"
    Write-Host "to boot-loop Windows 10 1809 (LibreHardwareMonitor issue #2483)."
}

Write-Host ""
Write-Host "Verify with:  sc.exe qc $ServiceName   and   sc.exe sdshow $ServiceName"
