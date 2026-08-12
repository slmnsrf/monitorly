<#
    Generates the music bed and the sound effects from promo/script.json, with ElevenLabs.

    There is no voiceover. The text on screen is the narration, so the only thing this fetches
    is the sound: one music bed and the five effects. That also means the cut is not derived
    from anything measured -- each beat's length is set in script.json, and the video moves at
    the speed the argument wants rather than the speed a person reads it aloud.

    The API key is never stored in the repo. Pass it in:

        $env:ELEVENLABS_API_KEY = '...'
        .\promo\tools\Build-Audio.ps1

    Nothing is re-requested unless it is missing. -Force overrides that, which is what you
    want after editing a prompt, since a prompt change does not rename its file.
#>
[CmdletBinding()]
param(
    [string]$ApiKey = $env:ELEVENLABS_API_KEY,
    [switch]$Force,
    [ValidateSet('all', 'music', 'sfx')] [string]$Only = 'all'
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($ApiKey)) {
    throw "No API key. Set ELEVENLABS_API_KEY or pass -ApiKey. It is never read from the repo."
}

$promo = Split-Path $PSScriptRoot -Parent
$script = Get-Content (Join-Path $promo 'script.json') -Raw | ConvertFrom-Json
$headers = @{ 'xi-api-key' = $ApiKey; 'Content-Type' = 'application/json' }

$audioDir = Join-Path $promo 'public\audio'
New-Item -ItemType Directory -Force -Path $audioDir | Out-Null

function Invoke-Audio {
    param([string]$Uri, [hashtable]$Body, [string]$OutFile, [string]$Label)

    $json = $Body | ConvertTo-Json -Depth 6
    $response = Invoke-WebRequest -Uri $Uri -Method Post -Headers $headers -Body $json `
        -OutFile $OutFile -PassThru -SkipHttpErrorCheck

    if ($response.StatusCode -ne 200) {
        $detail = if (Test-Path $OutFile) { Get-Content $OutFile -Raw } else { '' }
        throw "$Label failed with status $($response.StatusCode). $detail"
    }

    Write-Host ("  + {0,-12} {1,8:N0} bytes" -f $Label, (Get-Item $OutFile).Length)
}

if ($Only -in 'all', 'music') {
    Write-Host "music"
    $file = Join-Path $audioDir 'music.mp3'

    if ((Test-Path $file) -and -not $Force) {
        Write-Host "  = music        unchanged"
    }
    else {
        Invoke-Audio -Label 'music' -OutFile $file `
            -Uri 'https://api.elevenlabs.io/v1/music' `
            -Body @{ prompt = $script.music.prompt; music_length_ms = $script.music.lengthMs }
    }
    Write-Host ""
}

if ($Only -in 'all', 'sfx') {
    Write-Host "effects"
    foreach ($effect in $script.sfx) {
        $file = Join-Path $audioDir "$($effect.id).mp3"

        if ((Test-Path $file) -and -not $Force) {
            Write-Host ("  = {0,-12} unchanged" -f $effect.id)
            continue
        }

        Invoke-Audio -Label $effect.id -OutFile $file `
            -Uri 'https://api.elevenlabs.io/v1/sound-generation' `
            -Body @{ text = $effect.prompt; duration_seconds = $effect.seconds; prompt_influence = 0.6 }
    }
}

# The beats are the whole timeline now, so it is worth saying out loud what they add up to.
$total = ($script.beats | Measure-Object -Property seconds -Sum).Sum
Write-Host ""
Write-Host ("{0} beat(s), {1:N1}s of video." -f $script.beats.Count, $total)
