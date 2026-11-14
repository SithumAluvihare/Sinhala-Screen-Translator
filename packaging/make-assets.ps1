# Draws the Store / Start menu icons (the same green badge the app draws for its tray icon)
# into packaging\Assets. Run again only if the icon design changes.
#
#   powershell -ExecutionPolicy Bypass -File packaging\make-assets.ps1

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$assets = Join-Path $PSScriptRoot 'Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

$brand = [System.Drawing.Color]::FromArgb(0x1B, 0x6B, 0x47)
$glyph = [string][char]0x0DC3 + [char]0x0DD2      # Sinhala "si"

function New-Canvas([int]$width, [int]$height) {
    $bitmap = New-Object System.Drawing.Bitmap($width, $height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAliasGridFit
    $g.Clear([System.Drawing.Color]::Transparent)
    return $bitmap, $g
}

# Draws the rounded green square with the glyph, centred at (cx, cy) with the given side length.
function Add-Badge($g, [single]$cx, [single]$cy, [single]$side) {
    $x = $cx - $side / 2
    $y = $cy - $side / 2
    $d = $side * 0.44
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $side - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $side - $d, $y + $side - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $side - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    $fill = New-Object System.Drawing.SolidBrush($brand)
    $g.FillPath($fill, $path)

    $font = New-Object System.Drawing.Font('Nirmala UI', [single]($side * 0.46), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $format = New-Object System.Drawing.StringFormat
    $format.Alignment = [System.Drawing.StringAlignment]::Center
    $format.LineAlignment = [System.Drawing.StringAlignment]::Center
    $rect = New-Object System.Drawing.RectangleF($x, [single]($y + $side * 0.02), $side, $side)
    $g.DrawString($glyph, $font, [System.Drawing.Brushes]::White, $rect, $format)

    $font.Dispose(); $fill.Dispose(); $path.Dispose(); $format.Dispose()
}

# $fill is how much of the shorter side the badge covers (1.0 = edge to edge).
function Save-Icon([string]$name, [int]$width, [int]$height, [double]$fill) {
    $bitmap, $g = New-Canvas $width $height
    $side = [Math]::Min($width, $height) * $fill
    Add-Badge $g ($width / 2) ($height / 2) $side
    $g.Dispose()
    $bitmap.Save((Join-Path $assets $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    Write-Host "  $name"
}

Write-Host "Writing icons to $assets"

# Small icon: Start menu list, taskbar, search. The exact-size versions fill the whole square.
foreach ($scale in 100, 200, 400) {
    $px = 44 * $scale / 100
    Save-Icon "Square44x44Logo.scale-$scale.png" $px $px 0.84
}
foreach ($size in 16, 24, 32, 48, 256) {
    Save-Icon "Square44x44Logo.targetsize-$size.png" $size $size 1.0
    Save-Icon "Square44x44Logo.targetsize-${size}_altform-unplated.png" $size $size 1.0
}

# Medium and wide tiles, and the Store logo.
foreach ($scale in 100, 200) {
    $f = $scale / 100
    Save-Icon "Square150x150Logo.scale-$scale.png" (150 * $f) (150 * $f) 0.56
    Save-Icon "Wide310x150Logo.scale-$scale.png" (310 * $f) (150 * $f) 0.56
    Save-Icon "StoreLogo.scale-$scale.png" (50 * $f) (50 * $f) 0.90
}

Write-Host "Done."
