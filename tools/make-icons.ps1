# Draws the app and tray icons into Assets\. Run once after changing the design:
#
#   pwsh tools\make-icons.ps1 [-PreviewDir <folder>]
#
# Every size is drawn on its own canvas instead of scaling one bitmap, so thin
# strokes stay crisp at 100–250 % DPI. The tray picks the frame matching the DPI.

param([string]$PreviewDir)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$assets = Join-Path (Split-Path -Parent $PSScriptRoot) 'Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

$sizes = 16, 20, 24, 32, 40, 48, 64, 256

function New-RoundPen([float]$width, [System.Drawing.Color]$c) {
    $p = [System.Drawing.Pen]::new($c, $width)
    $p.StartCap = 'Round'; $p.EndCap = 'Round'; $p.LineJoin = 'Round'
    return $p
}

function New-Frame([int]$s, [System.Drawing.Color]$color, [bool]$warn) {
    $bmp = [System.Drawing.Bitmap]::new($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'

    # Wi-Fi mark: the Wifi glyph (E701) from Segoe Fluent Icons, scaled to the frame.
    $cx = $s / 2.0
    $wifi = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $wifi.AddString([string][char]0xE701, [System.Drawing.FontFamily]::new('Segoe Fluent Icons'), 0, 100, [System.Drawing.PointF]::new(0, 0), [System.Drawing.StringFormat]::GenericTypographic)
    $wb = $wifi.GetBounds()
    $wk = ($s * 0.96) / $wb.Width
    $m = [System.Drawing.Drawing2D.Matrix]::new()
    $m.Translate([float]($cx - $wb.Width * $wk / 2), [float]($s * 0.90 - $wb.Height * $wk))
    $m.Scale([float]$wk, [float]$wk)
    $m.Translate([float](-$wb.X), [float](-$wb.Y))
    $wifi.Transform($m)
    $g.FillPath([System.Drawing.SolidBrush]::new($color), $wifi)

    # The letter A as strokes with round caps and joins: that gives it rounded corners.
    $t = [Math]::Max(1.6, $s * 0.09)
    # The apex's outer edge sits on the top arc's outer edge, so the letter doesn't stick out.
    $top = $wifi.GetBounds().Top + $t / 2
    # Low enough that the inner arc's middle falls inside the letter and is cleared with it.
    $bottom = $s * 0.75 - $t / 2
    $half = ($bottom - $top) * 0.42
    $apex = [System.Drawing.PointF]::new([float]$cx, [float]$top)
    $left = [System.Drawing.PointF]::new([float]($cx - $half), [float]$bottom)
    $right = [System.Drawing.PointF]::new([float]($cx + $half), [float]$bottom)
    $barY = $top + ($bottom - $top) * 0.64
    $barX = $half * 0.64
    $letter = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $letter.AddLines([System.Drawing.PointF[]]@($left, $apex, $right))
    $letter.StartFigure()
    $letter.AddLine([float]($cx - $barX), [float]$barY, [float]($cx + $barX), [float]$barY)

    # Clear the inside of the letter and a margin around it, so the arcs never touch it.
    $pad = [Math]::Max(1.0, $s * 0.06)
    $clear = [System.Drawing.Color]::Transparent
    $g.CompositingMode = 'SourceCopy'
    $g.FillPolygon([System.Drawing.SolidBrush]::new($clear), [System.Drawing.PointF[]]@($apex, $left, $right))
    $g.DrawPath((New-RoundPen ($t + 2 * $pad) $clear), $letter)
    $g.CompositingMode = 'SourceOver'
    $g.DrawPath((New-RoundPen $t $color), $letter)

    if ($warn) {
        # Red warning triangle over the bottom-right quarter: no location access, no scanning.
        $h = $s / 2.0
        # E814 = IncidentTriangle (filled) from Segoe Fluent Icons. Drawn as a path fitted to
        # the square: DrawString clipped the glyph's tip at its layout rectangle.
        $tri = [System.Drawing.Drawing2D.GraphicsPath]::new()
        $tri.AddString([string][char]0xE814, [System.Drawing.FontFamily]::new('Segoe Fluent Icons'), 0, 100, [System.Drawing.PointF]::new(0, 0), [System.Drawing.StringFormat]::GenericTypographic)
        $tb = $tri.GetBounds()
        $tk = $h / [Math]::Max($tb.Width, $tb.Height)
        $m = [System.Drawing.Drawing2D.Matrix]::new()
        $m.Translate([float]($s - $tb.Width * $tk), [float]($s - $tb.Height * $tk))
        $m.Scale([float]$tk, [float]$tk)
        $m.Translate([float](-$tb.X), [float](-$tb.Y))
        $tri.Transform($m)
        $g.FillPath([System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 0xE8, 0x11, 0x23)), $tri)
    }

    $g.Dispose()
    return $bmp
}

function Write-Ico([string]$file, [System.Drawing.Color]$color, [bool]$warn) {
    $frames = foreach ($s in $sizes) {
        $bmp = New-Frame $s $color $warn
        if ($PreviewDir) {
            New-Item -ItemType Directory -Force $PreviewDir | Out-Null
            $bmp.Save((Join-Path $PreviewDir ("{0}-{1}.png" -f [IO.Path]::GetFileNameWithoutExtension($file), $s)))
        }
        # Toast notifications want a PNG, not an ICO.
        if ($file -eq 'app.ico' -and $s -eq 256) { $bmp.Save((Join-Path $assets 'app.png')) }
        $ms = [IO.MemoryStream]::new()
        $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $bmp.Dispose()
        , @($s, $ms.ToArray())
    }

    # ICO with PNG frames: supported by Windows since Vista, by the resource compiler and by Inno Setup.
    $out = [IO.MemoryStream]::new()
    $w = [IO.BinaryWriter]::new($out)
    $w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$frames.Count)
    $offset = 6 + 16 * $frames.Count
    foreach ($f in $frames) {
        $dim = if ($f[0] -ge 256) { 0 } else { $f[0] }
        $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
        $w.Write([uint16]1); $w.Write([uint16]32)
        $w.Write([uint32]$f[1].Length); $w.Write([uint32]$offset)
        $offset += $f[1].Length
    }
    foreach ($f in $frames) { $w.Write([byte[]]$f[1]) }
    $w.Flush()
    [IO.File]::WriteAllBytes((Join-Path $assets $file), $out.ToArray())
    Write-Host "Wrote Assets\$file"
}

$white = [System.Drawing.Color]::White
$black = [System.Drawing.Color]::FromArgb(255, 0x1A, 0x1A, 0x1A)
$blue  = [System.Drawing.Color]::FromArgb(255, 0x00, 0x78, 0xD4)

# "dark"/"light" name the taskbar theme the icon is drawn for.
Write-Ico 'tray-dark.ico'       $white $false
Write-Ico 'tray-dark-warn.ico'  $white $true
Write-Ico 'tray-light.ico'      $black $false
Write-Ico 'tray-light-warn.ico' $black $true
Write-Ico 'app.ico'             $blue  $false
