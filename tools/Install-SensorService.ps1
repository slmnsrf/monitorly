<#
.SYNOPSIS
    Registers or removes the Cutout sensor service.

.DESCRIPTION
    A wrapper. The registration itself lives in Cutout.SensorService.exe, behind
    --register and --unregister, and this script only finds that binary and runs it.

    It used to own the logic: four sc.exe calls and a security descriptor. Two copies of
    an SDDL string in two languages is a thing that drifts, and when it drifts the symptom
    is a service the unelevated app silently cannot start -- so there is now one copy, in
    the binary that the app, this script and the MSI all call.

    The service runs as LocalSystem so it can open the PawnIO device and read ring0
    sensors: CPU package temperature, motherboard fan RPM, voltages. The Cutout UI never
    elevates, because it renders user-authored HTML and JavaScript, so anything privileged
    lives in the service instead.

    Most people will never need this. Settings shows an "Install sensor service" button
    that does the same thing with one Windows prompt and no path to type. This exists for
    scripted installs, for machines where UAC is blocked by policy, and for anyone who
    would rather see the command before running it.

.PARAMETER Path
    Folder containing Cutout.SensorService.exe. Defaults to this script's own folder, then
    the published output -- covering both the installed layout and a dev tree.

.PARAMETER Uninstall
    Stop and remove the service.

.EXAMPLE
    # From an elevated PowerShell:
    .\Install-SensorService.ps1

.EXAMPLE
    .\Install-SensorService.ps1 -Uninstall
#>
[CmdletBinding()]
param(
    [string] $Path,
    [switch] $Uninstall
)

$ErrorActionPreference = 'Stop'

$identity  = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "This script must run elevated. Registering a service requires administrator rights -- " +
          "which is exactly why the Cutout UI does not, and never will, run elevated itself."
}

# The script ships next to the binary in both distributions: the MSI puts them together in
# Program Files, and the portable zip is one folder. The dev tree is the odd one out.
$candidates = @()
if ($Path) { $candidates += $Path }
$candidates += $PSScriptRoot
$candidates += (Join-Path (Split-Path $PSScriptRoot -Parent) 'dist\Cutout')

$exe = $null
foreach ($candidate in $candidates) {
    $probe = Join-Path $candidate 'Cutout.SensorService.exe'
    if (Test-Path $probe) { $exe = $probe; break }
}

if (-not $exe) {
    throw "Could not find Cutout.SensorService.exe. Looked in: $($candidates -join '; '). " +
          "In a source tree, publish first: .\tools\Publish-Cutout.ps1"
}

$verb = if ($Uninstall) { '--unregister' } else { '--register' }

& $exe $verb
if ($LASTEXITCODE -ne 0) { throw "$exe $verb failed with exit code $LASTEXITCODE." }

if (-not $Uninstall) {
    Write-Host ""
    Write-Host "Verify with:  sc.exe qc CutoutSensors   and   sc.exe sdshow CutoutSensors"
}
