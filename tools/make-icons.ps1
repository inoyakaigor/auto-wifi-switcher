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

function New-Frame([int]$s, [System.Drawing.Color]$color, [bool]$warn) {
    $bmp = [System.Drawing.Bitmap]::new($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'

    # Wi-Fi mark: a dot near the bottom and three arcs around it. A big "A" sits in the
    # middle, and the arcs are cut around it so the letter never touches them.
    $cx = $s / 2.0
    $cy = $s * 0.90
    $stroke = [Math]::Max(1.3, $s * 0.07)
    $pen = [System.Drawing.Pen]::new($color, $stroke)
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    # The inner arc is wide so its ends show on both sides of the letter's legs.
    foreach ($arc in @(@(0.28, 150), @(0.52, 96), @(0.76, 80))) {
        $rad = $arc[0] * $s
        $g.DrawArc($pen, [float]($cx - $rad), [float]($cy - $rad), [float](2 * $rad), [float](2 * $rad), [float](-90 - $arc[1] / 2), [float]$arc[1])
    }
    $dot = [Math]::Max(1.0, $s * 0.06)
    $g.FillEllipse([System.Drawing.SolidBrush]::new($color), [float]($cx - $dot), [float]($cy - $dot), [float](2 * $dot), [float](2 * $dot))

    $path = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $family = [System.Drawing.FontFamily]::new('Segoe UI')
    $path.AddString('A', $family, [int][System.Drawing.FontStyle]::Bold, 100, [System.Drawing.PointF]::new(0, 0), [System.Drawing.StringFormat]::GenericTypographic)
    $b = $path.GetBounds()
    $k = ($s * 0.46) / $b.Height
    $m = [System.Drawing.Drawing2D.Matrix]::new()
    $m.Translate([float]($cx - $b.Width * $k / 2), [float]($s * 0.20))
    $m.Scale([float]$k, [float]$k)
    $m.Translate([float](-$b.X), [float](-$b.Y))
    $path.Transform($m)

    # Clear the letter's whole triangle plus a margin (arcs must not show inside the A), then draw it.
    $lb = $path.GetBounds()
    $pad = [Math]::Max(1.0, $s * 0.07)
    $hull = [System.Drawing.Drawing2D.GraphicsPath]::new()
    $hull.AddPolygon([System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new([float]$cx, [float]($lb.Top - $pad)),
        [System.Drawing.PointF]::new([float]($lb.Left - $pad), [float]($lb.Bottom + $pad)),
        [System.Drawing.PointF]::new([float]($lb.Right + $pad), [float]($lb.Bottom + $pad))))
    $gap = $path.Clone()
    $gap.Widen([System.Drawing.Pen]::new([System.Drawing.Color]::Black, [float](2 * $pad)))
    $clear = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::Transparent)
    $g.CompositingMode = 'SourceCopy'
    $g.FillPath($clear, $hull)
    $g.FillPath($clear, $gap)
    $g.FillPath($clear, $path)
    $g.CompositingMode = 'SourceOver'
    $g.FillPath([System.Drawing.SolidBrush]::new($color), $path)

    if ($warn) {
        # Red warning triangle over the bottom-right quarter: no location access, no scanning.
        $h = $s / 2.0
        $font = [System.Drawing.Font]::new('Segoe Fluent Icons', [float]$h, [System.Drawing.GraphicsUnit]::Pixel)
        $fmt = [System.Drawing.StringFormat]::new()
        $fmt.Alignment = 'Center'; $fmt.LineAlignment = 'Center'
        $rect = [System.Drawing.RectangleF]::new([float]($s - $h), [float]($s - $h), [float]$h, [float]$h)
        $g.TextRenderingHint = 'AntiAliasGridFit'
        # E814 = IncidentTriangle (filled) from Segoe Fluent Icons.
        $g.DrawString([string][char]0xE814, $font, [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(255, 0xE8, 0x11, 0x23)), $rect, $fmt)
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
