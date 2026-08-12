<#
    Turns promo/script.json into every sound the video makes: one MP3 per narrated line, a
    music bed per cut, and the sound effects — all from ElevenLabs.

    One file per line rather than one long take, because the video is cut to the narration and
    not the other way round: Remotion reads each cut's manifest and gives every scene exactly
    as long as its line actually takes. Re-word a line, re-run this, and the cut follows.

    The API key is never stored in the repo. Pass it in:

        $env:ELEVENLABS_API_KEY = '...'
        .\promo\tools\Build-Audio.ps1

    Nothing is re-requested unless the text or prompt that produced it changed, so editing one
    line costs one request rather than a dozen. -Force overrides that.
#>
[CmdletBinding()]
param(
    [string]$ApiKey = $env:ELEVENLABS_API_KEY,
    [switch]$Force,
    [ValidateSet('all', 'voice', 'music', 'sfx')] [string]$Only = 'all'
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($ApiKey)) {
    throw "No API key. Set ELEVENLABS_API_KEY or pass -ApiKey. It is never read from the repo."
}

$promo = Split-Path $PSScriptRoot -Parent
$script = Get-Content (Join-Path $promo 'script.json') -Raw | ConvertFrom-Json
$headers = @{ 'xi-api-key' = $ApiKey; 'Content-Type' = 'application/json' }

function Invoke-Audio {
    param([string]$Uri, [hashtable]$Body, [string]$OutFile, [string]$Label)

    $json = $Body | ConvertTo-Json -Depth 6
    $response = Invoke-WebRequest -Uri $Uri -Method Post -Headers $headers -Body $json `
        -OutFile $OutFile -PassThru -SkipHttpErrorCheck

    if ($response.StatusCode -ne 200) {
        $detail = if (Test-Path $OutFile) { Get-Content $OutFile -Raw } else { '' }
        throw "$Label failed with status $($response.StatusCode). $detail"
    }

    Write-Host ("  + {0,-22} {1,8:N0} bytes" -f $Label, (Get-Item $OutFile).Length)
}

# Durations are measured out of the files themselves rather than estimated from word count,
# which is the entire reason the cut can be trusted to match the voice.
Add-Type -AssemblyName PresentationCore

function Get-Seconds([string]$Path) {
    $player = New-Object System.Windows.Media.MediaPlayer
    $player.Open([Uri]$Path)

    $waited = 0
    while (-not $player.NaturalDuration.HasTimeSpan -and $waited -lt 6000) {
        Start-Sleep -Milliseconds 50
        $waited += 50
    }

    if (-not $player.NaturalDuration.HasTimeSpan) { $player.Close(); throw "Could not read the duration of $Path." }

    $value = [Math]::Round($player.NaturalDuration.TimeSpan.TotalSeconds, 3)
    $player.Close()
    return $value
}

# ─────────────────────────────────────────────────────────────────────────── narration

if ($Only -in 'all', 'voice') {
    foreach ($cutName in $script.cuts.PSObject.Properties.Name) {
        $cut = $script.cuts.$cutName
        $outDir = Join-Path $promo "public\vo\$cutName"
        New-Item -ItemType Directory -Force -Path $outDir | Out-Null

        $manifestPath = Join-Path $outDir 'manifest.json'
        $previous = @{}
        if ((Test-Path $manifestPath) -and -not $Force) {
            foreach ($e in (Get-Content $manifestPath -Raw | ConvertFrom-Json).lines) { $previous[$e.id] = $e }
        }

        Write-Host "$cutName cut"
        $entries = @()

        foreach ($line in $cut.lines) {
            $file = Join-Path $outDir "$($line.id).mp3"
            $old = $previous[$line.id]

            if (-not $Force -and $old -and $old.text -eq $line.text -and (Test-Path $file)) {
                Write-Host ("  = {0,-22} unchanged" -f $line.id)
                $entries += $old
                continue
            }

            Invoke-Audio -Label $line.id -OutFile $file `
                -Uri "https://api.elevenlabs.io/v1/text-to-speech/$($script.voice.id)?output_format=mp3_44100_128" `
                -Body @{
                    text     = $line.text
                    model_id = $script.voice.model
                    voice_settings = @{
                        stability         = $script.voice.stability
                        similarity_boost  = $script.voice.similarity_boost
                        style             = $script.voice.style
                        speed             = $script.voice.speed
                        use_speaker_boost = $true
                    }
                }

            $entries += [pscustomobject]@{
                id = $line.id; scene = $line.scene; text = $line.text
                file = "vo/$cutName/$($line.id).mp3"; seconds = 0.0
            }
        }

        foreach ($entry in $entries) {
            $entry.seconds = Get-Seconds (Join-Path $outDir (Split-Path $entry.file -Leaf))
        }

        $total = ($entries | Measure-Object -Property seconds -Sum).Sum
        [pscustomobject]@{ cut = $cutName; total = [Math]::Round($total, 2); lines = $entries } |
            ConvertTo-Json -Depth 5 | Set-Content $manifestPath -Encoding UTF8

        Write-Host ("  {0} line(s), {1:N1}s of narration" -f $entries.Count, $total)
        Write-Host ""
    }
}

# ─────────────────────────────────────────────────────────────────── music and effects

$audioDir = Join-Path $promo 'public\audio'
New-Item -ItemType Directory -Force -Path $audioDir | Out-Null

if ($Only -in 'all', 'music') {
    Write-Host "music"
    foreach ($cutName in $script.music.lengthMs.PSObject.Properties.Name) {
        $file = Join-Path $audioDir "music-$cutName.mp3"
        if ((Test-Path $file) -and -not $Force) {
            Write-Host ("  = music-{0,-15} unchanged" -f $cutName)
            continue
        }

        Invoke-Audio -Label "music-$cutName" -OutFile $file `
            -Uri 'https://api.elevenlabs.io/v1/music' `
            -Body @{ prompt = $script.music.prompt; music_length_ms = $script.music.lengthMs.$cutName }
    }
    Write-Host ""
}

if ($Only -in 'all', 'sfx') {
    Write-Host "effects"
    foreach ($effect in $script.sfx) {
        $file = Join-Path $audioDir "$($effect.id).mp3"
        if ((Test-Path $file) -and -not $Force) {
            Write-Host ("  = {0,-22} unchanged" -f $effect.id)
            continue
        }

        Invoke-Audio -Label $effect.id -OutFile $file `
            -Uri 'https://api.elevenlabs.io/v1/sound-generation' `
            -Body @{ text = $effect.prompt; duration_seconds = $effect.seconds; prompt_influence = 0.6 }
    }
}

Write-Host ""
Write-Host "Done."
