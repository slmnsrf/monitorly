#Requires -Version 7
<#
.SYNOPSIS
  Draws Monitorly's icon and writes the .ico and the PNGs the README uses.

.DESCRIPTION
  The mark is the product: a screen with a strip carved out of one edge, the strip lit and
  carrying readings. Nothing else on a desktop reserves screen space, so that is the thing
  worth being recognised by.

  Drawn in code rather than exported from a design tool because the icon has to work at
  nine sizes and the small ones are not the big one scaled down — below about 32 pixels the
  sparkline and the tick marks turn to mush, so they are dropped and the silhouette does
  the work. That rule lives here, next to the drawing, rather than in nine hand-edited files
  that drift.

  Re-run after changing anything here:
      pwsh tools/New-Icon.ps1
#>

[CmdletBinding()]
param(
    [string] $Root = (Split-Path $PSScriptRoot -Parent)
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.Drawing

# The window chrome's own palette, so the icon belongs to the same object as the app.
$SlabTop    = [System.Drawing.Color]::FromArgb(255, 0x28, 0x32, 0x3C)
$SlabBottom = [System.Drawing.Color]::FromArgb(255, 0x13, 0x18, 0x1D)
$AccentTop  = [System.Drawing.Color]::FromArgb(255, 0x62, 0xAC, 0xFF)
$AccentBase = [System.Drawing.Color]::FromArgb(255, 0x2C, 0x76, 0xDE)
$Ink        = [System.Drawing.Color]::FromArgb(255, 0xEC, 0xF2, 0xF8)
$InkDim     = [System.Drawing.Color]::FromArgb(190, 0x93, 0xA6, 0xBA)
$Carve      = [System.Drawing.Color]::FromArgb(255, 0x0B, 0x0E, 0x12)

function New-RoundedPath {
    param([float]$X, [float]$Y, [float]$W, [float]$H, [float]$R)

    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $R * 2
    if ($d -le 0) { $path.AddRectangle((New-Object System.Drawing.RectangleF $X, $Y, $W, $H)); return $path }

    $path.AddArc($X, $Y, $d, $d, 180, 90)
    $path.AddArc($X + $W - $d, $Y, $d, $d, 270, 90)
    $path.AddArc($X + $W - $d, $Y + $H - $d, $d, $d, 0, 90)
    $path.AddArc($X, $Y + $H - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function New-Icon {
    param([int]$S)

    $bmp = New-Object System.Drawing.Bitmap $S, $S, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    # Below this the ticks and the trace are a smear, so the icon is its silhouette: a dark
    # screen with one lit edge. Detail that cannot be resolved is not detail, it is noise.
    $detailed = $S -ge 32
    $fine = $S -ge 48

    $pad = [float]($S * 0.055)
    $w = [float]($S - 2 * $pad)
    $h = $w
    $y = [float](($S - $h) / 2)
    $radius = [float]($S * 0.215)

    $body = New-RoundedPath $pad $y $w $h $radius

    # --- the screen
    $rect = New-Object System.Drawing.RectangleF $pad, $y, $w, $h
    $shell = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, $SlabTop, $SlabBottom, 90.0
    $g.FillPath($shell, $body)
    $shell.Dispose()

    $g.SetClip($body)

    $bandX = [float]($pad + $w * 0.665)

    # --- a window, stopping short of the band
    #
    # The empty two thirds was the whole problem with the first two attempts: the band was
    # the subject and everything else was blank, so the icon read as a sidebar on nothing.
    # A window that ends where the band begins is the product's actual claim — the space is
    # genuinely reserved, and maximised windows size around it — and it earns the space it
    # takes up in the frame.
    if ($detailed) {
        $winX = [float]($pad + $w * 0.085)
        $winY = [float]($y + $h * 0.195)
        $winW = [float]($bandX - $winX - $w * 0.085)
        $winH = [float]($h * 0.61)
        $winR = [float]($h * 0.055)

        # Kept dark and low-contrast on purpose. The window is context, not subject — at the
        # brightness it started out it competed with the band, and an icon with two subjects
        # has none.
        $winRect = New-Object System.Drawing.RectangleF $winX, $winY, $winW, $winH
        $winBrush = New-Object System.Drawing.Drawing2D.LinearGradientBrush $winRect,
            ([System.Drawing.Color]::FromArgb(255, 0x2C, 0x36, 0x40)),
            ([System.Drawing.Color]::FromArgb(255, 0x1C, 0x24, 0x2B)), 90.0

        $win = New-RoundedPath $winX $winY $winW $winH $winR
        $g.FillPath($winBrush, $win)
        $winBrush.Dispose()

        if ($fine) {
            # A title bar, rather than lines of body text. It says "window" in one stroke,
            # where the two text lines said "document" and started a second conversation.
            $g.Save() | Out-Null
            $g.SetClip($win, [System.Drawing.Drawing2D.CombineMode]::Intersect)

            $barH = [float]($winH * 0.20)
            $barBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(40, 255, 255, 255))
            $g.FillRectangle($barBrush, $winX, $winY, $winW, $barH)
            $barBrush.Dispose()

            $dot = [float]($S * 0.026)
            $dotBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(70, 255, 255, 255))
            for ($d = 0; $d -lt 2; $d++) {
                $g.FillEllipse($dotBrush,
                    [float]($winX + $winW * 0.075 + $d * $dot * 1.9),
                    [float]($winY + $barH / 2 - $dot / 2), $dot, $dot)
            }
            $dotBrush.Dispose()

            $g.SetClip($body)
        }

        $winEdge = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(30, 255, 255, 255)),
            ([float][Math]::Max(1.0, $S * 0.010))
        $g.DrawPath($winEdge, $win)
        $winEdge.Dispose()
        $win.Dispose()
    }

    # --- the band, clipped to the screen so it inherits the two right-hand corners
    $bandRect = New-Object System.Drawing.RectangleF $bandX, $y, ($pad + $w - $bandX), $h
    $band = New-Object System.Drawing.Drawing2D.LinearGradientBrush $bandRect, $AccentTop, $AccentBase, 90.0
    $g.FillRectangle($band, $bandRect)
    $band.Dispose()

    # The cut. Without it the band reads as paint on the screen rather than as a strip taken
    # out of it, and being taken out of it is the entire product. Softened from solid black,
    # which at 512 was a bar in its own right.
    $cut = [float][Math]::Max(1.0, $S * 0.016)
    $cutBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(150, $Carve))
    $g.FillRectangle($cutBrush, ($bandX - $cut), $y, $cut, $h)
    $cutBrush.Dispose()

    if ($detailed) {
        # Three tiles down the band, each with a meter under it — the band as it actually
        # looks. Bare bars read as lines of text and turned the icon into a documents app.
        $tileX = [float]($bandX + $w * 0.035)
        $tileW = [float](($pad + $w) - $tileX - $w * 0.045)
        $tileH = [float]($h * 0.172)
        $tops = @(0.215, 0.414, 0.613)

        # Filled to different levels, because three identical meters read as a logo and
        # four-fifths of the point is that these are live.
        $levels = @(0.72, 0.34, 0.55)

        $glass = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(64, 6, 24, 48))
        $trackBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(80, 255, 255, 255))
        $fillBrush = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(245, $Ink))

        for ($i = 0; $i -lt 3; $i++) {
            $ty = [float]($y + $h * $tops[$i])

            $tile = New-RoundedPath $tileX $ty $tileW $tileH ($tileH * 0.26)
            $g.FillPath($glass, $tile)
            $tile.Dispose()

            if ($fine) {
                # A meter across the foot of each tile, with the unfilled part still visible:
                # a bar with no track is a shape, a bar in a track is a reading.
                $mh = [float]([Math]::Max(1.0, $S * 0.022))
                $mx = [float]($tileX + $tileW * 0.14)
                $mw = [float]($tileW * 0.72)
                $my = [float]($ty + $tileH * 0.66)

                $track = New-RoundedPath $mx $my $mw $mh ($mh / 2)
                $g.FillPath($trackBrush, $track)
                $track.Dispose()

                $lit = New-RoundedPath $mx $my ([float]($mw * $levels[$i])) $mh ($mh / 2)
                $g.FillPath($fillBrush, $lit)
                $lit.Dispose()
            }
            else {
                # At 32 the meter is one pixel of track and one of fill, which is grey mush.
                # The tile keeps a single solid bar instead.
                $mh = [float]([Math]::Max(1.0, $S * 0.030))
                $mx = [float]($tileX + $tileW * 0.14)
                $my = [float]($ty + $tileH * 0.60)
                $bar = New-RoundedPath $mx $my ([float]($tileW * 0.72 * $levels[$i])) $mh ($mh / 2)
                $g.FillPath($fillBrush, $bar)
                $bar.Dispose()
            }
        }

        $glass.Dispose(); $trackBrush.Dispose(); $fillBrush.Dispose()
    }

    $g.ResetClip()

    # --- a hairline, so the icon keeps an edge on a light taskbar as well as a dark one
    $edge = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(46, 255, 255, 255)), ([float][Math]::Max(1.0, $S * 0.012))
    $g.DrawPath($edge, $body)
    $edge.Dispose()

    $body.Dispose()
    $g.Dispose()
    return $bmp
}

# A frame as a bottom-up 32-bit DIB, the original ICO encoding.
#
# PNG frames would be smaller and Explorer reads them, but System.Drawing.Icon parses the
# container itself and does not handle them — and that is the type the tray uses. An icon
# that renders everywhere except in the app's own tray is not a working icon, so anything
# small enough for the tray to ask for is written the way the tray can read.
function Get-DibFrame {
    param([System.Drawing.Bitmap]$Bitmap)

    $w = $Bitmap.Width
    $h = $Bitmap.Height

    $rect = New-Object System.Drawing.Rectangle 0, 0, $w, $h
    $data = $Bitmap.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)

    $pixels = New-Object byte[] ($data.Stride * $h)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    $Bitmap.UnlockBits($data)

    $out = New-Object System.IO.MemoryStream
    $w2 = New-Object System.IO.BinaryWriter $out

    # BITMAPINFOHEADER. The doubled height is the format's own quirk: it counts the colour
    # image and the mask below it as one bitmap.
    $w2.Write([uint32]40)
    $w2.Write([int32]$w)
    $w2.Write([int32]($h * 2))
    $w2.Write([uint16]1)
    $w2.Write([uint16]32)
    $w2.Write([uint32]0)                       # BI_RGB
    $w2.Write([uint32]($w * $h * 4))
    $w2.Write([int32]0); $w2.Write([int32]0)
    $w2.Write([uint32]0); $w2.Write([uint32]0)

    # Bottom-up, which is why this cannot be a straight copy of the buffer.
    for ($row = $h - 1; $row -ge 0; $row--) {
        $w2.Write($pixels, $row * $data.Stride, $w * 4)
    }

    # The AND mask, left empty: at 32 bits the alpha channel is the mask, but the bytes
    # still have to be there or the frame is malformed.
    $maskStride = [int]([Math]::Floor(($w + 31) / 32) * 4)
    $w2.Write((New-Object byte[] ($maskStride * $h)))

    $w2.Flush()
    $bytes = $out.ToArray()
    $w2.Dispose(); $out.Dispose()

    # The leading comma matters. `return $bytes` unrolls the array into the pipeline and the
    # caller gets an Object[] of boxed bytes, which counts the same and writes as nothing —
    # the first version of this wrote a directory promising 59KB into a 16KB file.
    return , $bytes
}

function Save-Ico {
    param([int[]]$Sizes, [string]$Path)

    $blobs = foreach ($s in $Sizes) {
        $bmp = New-Icon $s

        if ($s -ge 128) {
            # Above 64 a DIB frame is a quarter of a megabyte and nothing asks Icon for one.
            $ms = New-Object System.IO.MemoryStream
            $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
            [byte[]]$bytes = $ms.ToArray()
            $ms.Dispose()
        }
        else {
            [byte[]]$bytes = Get-DibFrame $bmp
        }

        $bmp.Dispose()
        [pscustomobject]@{ Size = $s; Bytes = $bytes }
    }

    $out = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter $out

    $w.Write([uint16]0)                 # reserved
    $w.Write([uint16]1)                 # 1 = icon
    $w.Write([uint16]$blobs.Count)

    # Directory entries come first, so every offset counts the whole directory.
    $offset = 6 + 16 * $blobs.Count
    foreach ($b in $blobs) {
        $w.Write([byte]($(if ($b.Size -ge 256) { 0 } else { $b.Size })))   # 0 means 256
        $w.Write([byte]($(if ($b.Size -ge 256) { 0 } else { $b.Size })))
        $w.Write([byte]0)               # palette size, none
        $w.Write([byte]0)               # reserved
        $w.Write([uint16]1)             # colour planes
        $w.Write([uint16]32)            # bits per pixel
        $w.Write([uint32]$b.Bytes.Length)
        $w.Write([uint32]$offset)
        $offset += $b.Bytes.Length
    }

    foreach ($b in $blobs) { $w.Write($b.Bytes) }

    $w.Flush()
    [System.IO.File]::WriteAllBytes($Path, $out.ToArray())
    $w.Dispose(); $out.Dispose()
}

$assets = Join-Path $Root 'src/Cutout.Host/Assets'
$docs = Join-Path $Root 'assets'
New-Item -ItemType Directory -Force $assets | Out-Null
New-Item -ItemType Directory -Force $docs | Out-Null

# Every size Windows asks for: taskbar, Alt+Tab, Explorer's four view modes, and the
# 256 the Start menu and the file properties dialog use.
Save-Ico @(16, 20, 24, 32, 40, 48, 64, 128, 256) (Join-Path $assets 'monitorly.ico')

foreach ($s in 256, 512) {
    $bmp = New-Icon $s
    $bmp.Save((Join-Path $docs "icon-$s.png"), [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
}

# A contact sheet, so a change can be judged at the sizes it will actually be seen at
# rather than only at 512.
$sheet = New-Object System.Drawing.Bitmap 560, 150
$g = [System.Drawing.Graphics]::FromImage($sheet)
$g.Clear([System.Drawing.Color]::FromArgb(255, 32, 32, 32))
$x = 16
foreach ($s in 16, 24, 32, 48, 64, 128) {
    $bmp = New-Icon $s
    $g.DrawImage($bmp, $x, [int]((150 - $s) / 2), $s, $s)
    $bmp.Dispose()
    $x += $s + 18
}
$g.Dispose()
$sheet.Save((Join-Path $docs 'icon-sizes.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$sheet.Dispose()

Write-Host "Wrote $assets\monitorly.ico and the PNGs in $docs"
