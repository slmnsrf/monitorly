<#
.SYNOPSIS
    Publishes an AIDA64-shaped sensor block so the `aida64:` provider can be exercised
    without AIDA64 installed.

.DESCRIPTION
    Writes FinalWire's documented export -- a null-terminated char* of XML-shaped tags --
    into a shared memory section named exactly what the AIDA64 Engineer manual specifies
    ("Shared Memory": AIDA64_SensorValues, available in the local and global namespace).

    Nothing in this script is Cutout code. It is deliberately the *other side* of the
    contract, so that Cutout's real provider, under its real default section names, runs
    against something it did not write. That closes everything in the integration except
    one question -- whether AIDA64 itself writes what its manual says -- which cannot be
    answered without AIDA64.

    Local namespace rather than Global: creating a Global section needs
    SeCreateGlobalPrivilege, and an unelevated AIDA64 would create a local one too. Cutout
    tries Global first and falls back to local, so this exercises the fallback exactly as
    an unelevated AIDA64 would.

    Values change every tick on purpose. A frozen reading and a live one look identical in
    a screenshot, and the point of the exercise is to see the panel follow.

.PARAMETER Seconds
    How long to keep publishing. The section disappears when this exits, which is also how
    you test the departure path: Cutout should mark those addresses unavailable with a
    reason and dim any widget bound to one, rather than showing the last value as current.

.EXAMPLE
    # In one window:
    .\tools\Emulate-Aida64.ps1 -Seconds 600

    # In another:
    .\src\Cutout.Host\bin\Debug\net8.0-windows\Cutout.exe --sensors
#>
param([int]$Seconds = 600)

$name = 'AIDA64_SensorValues'
$size = 16384

try {
    $mmf = [System.IO.MemoryMappedFiles.MemoryMappedFile]::CreateNew($name, $size)
}
catch {
    Write-Error "Could not create '$name'. Is AIDA64 already running, or another copy of this script?"
    exit 1
}

$view = $mmf.CreateViewAccessor()
Write-Host "Publishing '$name' for ${Seconds}s. Cutout should now list aida64: addresses."

$deadline = (Get-Date).AddSeconds($Seconds)
$i = 0
try {
    while ((Get-Date) -lt $deadline) {
        $cpu  = 40 + ($i % 20)
        $gpu  = 55 + ($i % 10)
        $fan  = 1200 + (($i * 7) % 400)
        $volt = 1.20 + (($i % 5) / 100.0)
        $v    = $volt.ToString('0.00', [cultureinfo]::InvariantCulture)

        # temp/fan/volt are the three categories FinalWire's own figure shows; pwr is one
        # their registry export implies. The provider is generic over the element name, so
        # including an unshown category checks that it is carried through rather than dropped.
        $payload =
            "<temp><id>TCPU</id><label>CPU</label><value>$cpu</value></temp>" +
            "<temp><id>TGPU1</id><label>GPU</label><value>$gpu</value></temp>" +
            "<temp><id>TMOBO</id><label>Motherboard</label><value>38</value></temp>" +
            "<fan><id>FCPU</id><label>CPU</label><value>$fan</value></fan>" +
            "<volt><id>VCPU</id><label>CPU Core</label><value>$v</value></volt>" +
            "<pwr><id>PCPUPKG</id><label>CPU Package</label><value>15.98</value></pwr>"

        $bytes = [Text.Encoding]::UTF8.GetBytes($payload)
        $view.WriteArray(0, $bytes, 0, $bytes.Length)
        $view.Write($bytes.Length, [byte]0)   # the documented terminator

        Start-Sleep -Milliseconds 900
        $i++
    }
}
finally {
    $view.Dispose()
    $mmf.Dispose()
    Write-Host "Stopped. Cutout should now report those addresses as unavailable."
}
