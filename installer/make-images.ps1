# Draws the installer wizard images (BMP) with the Shade icon: a dark rounded screen with a white bar.
# Run once after changing the design: powershell -File installer\make-images.ps1
Add-Type -AssemblyName System.Drawing
$dir = $PSScriptRoot

function RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); return $p
}

# icon drawn in a box of size $s whose top-left is ($x, $y); same proportions as the 32 px tray icon
function DrawIcon($g, [float]$x, [float]$y, [float]$s) {
    $k = $s / 32.0
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(255, 44, 44, 48))), (RoundRect ($x + 1 * $k) ($y + 5 * $k) (30 * $k) (22 * $k) (7 * $k)))
    $g.FillPath([Drawing.Brushes]::White, (RoundRect ($x + 9 * $k) ($y + 21 * $k) (14 * $k) (3 * $k) (1.5 * $k)))
}

function New-Image([int]$w, [int]$h, [Drawing.Color]$bg, [float]$iconSize, [string]$name) {
    $b = New-Object Drawing.Bitmap $w, $h, ([Drawing.Imaging.PixelFormat]::Format24bppRgb)
    $g = [Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $g.Clear($bg)
    DrawIcon $g (($w - $iconSize) / 2) (($h - $iconSize) / 2) $iconSize
    $g.Dispose()
    $b.Save((Join-Path $dir $name), [Drawing.Imaging.ImageFormat]::Bmp); $b.Dispose()
}

$white = [Drawing.Color]::White
$light = [Drawing.Color]::FromArgb(255, 242, 242, 247)
# small image (top right of the inner pages): 100 % and 200 %
New-Image 55 58 $white 46 'wizard-small-100.bmp'
New-Image 110 106 $white 92 'wizard-small-200.bmp'
# large image (left side of the welcome and finish pages): 100 % and 200 %
New-Image 164 314 $light 112 'wizard-100.bmp'
New-Image 328 604 $light 224 'wizard-200.bmp'
