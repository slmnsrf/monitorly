<#
.SYNOPSIS
    Authenticode-signs the Cutout binaries and MSI.

.DESCRIPTION
    Unsigned binaries are the largest remaining adoption barrier for a downloaded desktop
    utility: SmartScreen shows "Windows protected your PC" on first run, and a per-machine
    MSI shows an unknown-publisher UAC prompt. Neither is fixable in code -- both need a
    certificate -- so this script exists to make signing a configuration step rather than
    a development task.

    Accepts either a PFX file or a certificate already in the local store (which is how
    hardware tokens and EV certificates are normally used, since their private key cannot
    be exported to a file).

    Note on reputation: an ordinary OV code-signing certificate does not clear SmartScreen
    immediately. Reputation accrues per publisher over downloads and time. An EV
    certificate carries reputation from the first signature, which is the only way to
    avoid the warning on day one.

.PARAMETER Path
    Folder to sign. Defaults to dist\Cutout.

.PARAMETER PfxPath
    Path to a .pfx. Prompts for the password unless -PfxPassword is supplied.

.PARAMETER Thumbprint
    Thumbprint of a certificate in Cert:\CurrentUser\My. Use this for tokens and EV certs.

.PARAMETER TimestampUrl
    RFC 3161 timestamp server. Timestamping is not optional: without it every signature
    becomes invalid the moment the certificate expires, including on copies already
    installed.

.EXAMPLE
    .\Sign-Cutout.ps1 -PfxPath .\cutout.pfx

.EXAMPLE
    .\Sign-Cutout.ps1 -Thumbprint A1B2C3... -Path dist\Cutout
#>
[CmdletBinding(DefaultParameterSetName = 'Pfx')]
param(
    [string] $Path = 'dist\Cutout',
    [Parameter(ParameterSetName = 'Pfx')]   [string] $PfxPath,
    [Parameter(ParameterSetName = 'Pfx')]   [string] $PfxPassword,
    [Parameter(ParameterSetName = 'Store')] [string] $Thumbprint,
    [string] $TimestampUrl = 'http://timestamp.digicert.com'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    function Find-SignTool {
        $existing = Get-Command signtool.exe -ErrorAction SilentlyContinue
        if ($existing) { return $existing.Source }

        # signtool ships with the Windows SDK, not with Windows. Prefer the newest.
        $candidates = Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin' -Recurse `
            -Filter signtool.exe -ErrorAction SilentlyContinue |
            Where-Object { $_.FullName -match '\\x64\\' } |
            Sort-Object FullName -Descending

        if ($candidates) { return $candidates[0].FullName }

        throw "signtool.exe not found. Install the Windows SDK (Signing Tools component)."
    }

    $signtool = Find-SignTool
    Write-Host "signtool: $signtool"

    # Only sign what Windows actually verifies: our own executables and libraries. Signing
    # the whole self-contained folder would mean signing the .NET runtime's own already-
    # signed assemblies, which is slow and pointless.
    $targets = @()
    $targets += Get-ChildItem $Path -Filter 'Cutout*.exe' -ErrorAction SilentlyContinue
    $targets += Get-ChildItem $Path -Filter 'Cutout*.dll' -ErrorAction SilentlyContinue
    # Whatever package is sitting beside the published folder, rather than a version this
    # script has to be remembered to update. It hardcoded 1.0.0, so the first release after
    # a version bump would have shipped an unsigned MSI next to signed binaries — and
    # silently, because the signing run would still report success for everything it found.
    $targets += Get-ChildItem (Split-Path $Path -Parent) -Filter 'Cutout-*-x64.msi' `
                              -ErrorAction SilentlyContinue

    if (-not $targets) { throw "Nothing to sign under '$Path'. Publish first." }

    $common = @('sign', '/fd', 'SHA256', '/tr', $TimestampUrl, '/td', 'SHA256', '/v')

    if ($PSCmdlet.ParameterSetName -eq 'Store') {
        if (-not $Thumbprint) { throw "-Thumbprint is required when signing from the store." }
        $args = $common + @('/sha1', $Thumbprint)
    }
    else {
        if (-not $PfxPath) {
            throw "Supply -PfxPath or -Thumbprint. Cutout ships unsigned otherwise, which " +
                  "means SmartScreen warns on first run."
        }
        if (-not (Test-Path $PfxPath)) { throw "PFX not found: $PfxPath" }

        if (-not $PfxPassword) {
            $secure = Read-Host -AsSecureString "Password for $PfxPath"
            $PfxPassword = [Runtime.InteropServices.Marshal]::PtrToStringAuto(
                [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure))
        }
        $args = $common + @('/f', $PfxPath, '/p', $PfxPassword)
    }

    $failed = @()
    foreach ($target in $targets) {
        Write-Host "signing $($target.Name)..."
        & $signtool @args $target.FullName | Out-Null
        if ($LASTEXITCODE -ne 0) { $failed += $target.Name }
    }

    if ($failed) { throw "Signing failed for: $($failed -join ', ')" }

    Write-Host ""
    Write-Host "Signed $($targets.Count) file(s)." -ForegroundColor Green
    Write-Host "Verify with: signtool verify /pa /v <file>"
    Write-Host ""
    Write-Host "SmartScreen reputation accrues per publisher over downloads and time." -ForegroundColor Yellow
    Write-Host "An OV certificate will still warn initially; only EV carries reputation" -ForegroundColor Yellow
    Write-Host "from the first signature." -ForegroundColor Yellow
}
finally {
    Pop-Location
}
