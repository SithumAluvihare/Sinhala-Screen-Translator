# Draws the images for the "Store logos" section of the Partner Center listing page
# into packaging\store-listing.
#
#   powershell -ExecutionPolicy Bypass -File packaging\make-store-art.ps1

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$out = Join-Path $PSScriptRoot 'store-listing'
New-Item -ItemType Directory -Force $out | Out-Null

$brand = [System.Drawing.Color]::FromArgb(0x1B, 0x6B, 0x47)
$brandDark = [System.Drawing.Color]::FromArgb(0x0F, 0x3F, 0x2A)
$mint = [System.Drawing.Color]::FromArgb(0xBF, 0xE8, 0xD2)
$si = [string][char]0x0DC3 + [char]0x0DD2                                                        # "si"
$sinhala = -join ([char[]](0x0DC3, 0x0DD2, 0x0D82, 0x0DC4, 0x0DBD))                               # "Sinhala" in Sinhala

function New-Canvas([int]$width, [int]$height) {
    $bitmap = New-Object System.Drawing.Bitmap($width, $height, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.TextRenderingHint = [System.Drawing.Text.TextRenderingHint]::AntiAlias
    return $bitmap, $g
}

function New-RoundedRect([single]$x, [single]$y, [single]$side, [single]$radius) {
    $d = $radius * 2
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $side - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $side - $d, $y + $side - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $side - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

function Add-Text($g, [string]$text, [string]$fontName, [single]$size, $style, $color, [single]$centerX, [single]$y, [single]$width) {
    $font = New-Object System.Drawing.Font($fontName, $size, $style, [System.Drawing.GraphicsUnit]::Pixel)
    $format = New-Object System.Drawing.StringFormat
    $format.Alignment = [System.Drawing.StringAlignment]::Center
    $brush = New-Object System.Drawing.SolidBrush($color)
    $rect = New-Object System.Drawing.RectangleF([single]($centerX - $width / 2), $y, $width, [single]($size * 3))
    $g.DrawString($text, $font, $brush, $rect, $format)
    $font.Dispose(); $format.Dispose(); $brush.Dispose()
}

# Poster and box art: green background, white badge with the green glyph, name and tagline.
function Save-Art([string]$name, [int]$width, [int]$height) {
    $bitmap, $g = New-Canvas $width $height
    $bounds = New-Object System.Drawing.Rectangle(0, 0, $width, $height)
    $background = New-Object System.Drawing.Drawing2D.LinearGradientBrush($bounds, $brand, $brandDark, 60.0)
    $g.FillRectangle($background, $bounds)
    $background.Dispose()

    $u = $width / 100.0                      # everything is sized from the width
    $cx = $width / 2.0
    $side = 44 * $u
    $blockHeight = $side + 34 * $u           # badge + gap + text
    $top = ($height - $blockHeight) / 2.0

    $path = New-RoundedRect ($cx - $side / 2) $top $side ($side * 0.22)
    $g.FillPath([System.Drawing.Brushes]::White, $path)
    $path.Dispose()

    $glyphFont = New-Object System.Drawing.Font('Nirmala UI', [single]($side * 0.46), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $format = New-Object System.Drawing.StringFormat
    $format.Alignment = [System.Drawing.StringAlignment]::Center
    $format.LineAlignment = [System.Drawing.StringAlignment]::Center
    $glyphBrush = New-Object System.Drawing.SolidBrush($brand)
    $g.DrawString($si, $glyphFont, $glyphBrush, (New-Object System.Drawing.RectangleF([single]($cx - $side / 2), [single]($top + $side * 0.02), [single]$side, [single]$side)), $format)
    $glyphFont.Dispose(); $format.Dispose(); $glyphBrush.Dispose()

    $textTop = $top + $side + 9 * $u
    Add-Text $g 'Sinhala Studio' 'Segoe UI Semibold' (8.6 * $u) ([System.Drawing.FontStyle]::Regular) ([System.Drawing.Color]::White) $cx $textTop $width
    Add-Text $g 'Text and voice translator' 'Segoe UI' (5.6 * $u) ([System.Drawing.FontStyle]::Regular) ([System.Drawing.Color]::White) $cx ($textTop + 11.2 * $u) $width
    Add-Text $g ("English  " + [char]0x2192 + "  $sinhala") 'Nirmala UI' (5.2 * $u) ([System.Drawing.FontStyle]::Regular) $mint $cx ($textTop + 20.5 * $u) $width

    $g.Dispose()
    $bitmap.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    Write-Host "  $name"
}

# App tile icons: the green badge, edge to edge.
function Save-Tile([string]$name, [int]$size) {
    $bitmap, $g = New-Canvas $size $size
    $g.Clear([System.Drawing.Color]::Transparent)
    $path = New-RoundedRect 0 0 $size ($size * 0.22)
    $fill = New-Object System.Drawing.SolidBrush($brand)
    $g.FillPath($fill, $path)
    $font = New-Object System.Drawing.Font('Nirmala UI', [single]($size * 0.46), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $format = New-Object System.Drawing.StringFormat
    $format.Alignment = [System.Drawing.StringAlignment]::Center
    $format.LineAlignment = [System.Drawing.StringAlignment]::Center
    $g.DrawString($si, $font, [System.Drawing.Brushes]::White, (New-Object System.Drawing.RectangleF(0, [single]($size * 0.02), $size, $size)), $format)
    $font.Dispose(); $format.Dispose(); $fill.Dispose(); $path.Dispose(); $g.Dispose()
    $bitmap.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    Write-Host "  $name"
}

# Super hero art (wide banner at the top of the listing). The Store forbids the product's title here,
# so it shows only the badge and "English -> Sinhala".
function Save-Hero([string]$name, [int]$width, [int]$height) {
    $bitmap, $g = New-Canvas $width $height
    $bounds = New-Object System.Drawing.Rectangle(0, 0, $width, $height)
    $background = New-Object System.Drawing.Drawing2D.LinearGradientBrush($bounds, $brand, $brandDark, 30.0)
    $g.FillRectangle($background, $bounds)
    $background.Dispose()

    $u = $height / 100.0
    $cx = $width / 2.0
    $side = 40 * $u
    $top = ($height - ($side + 20 * $u)) / 2.0

    $path = New-RoundedRect ($cx - $side / 2) $top $side ($side * 0.22)
    $g.FillPath([System.Drawing.Brushes]::White, $path)
    $path.Dispose()

    $glyphFont = New-Object System.Drawing.Font('Nirmala UI', [single]($side * 0.46), [System.Drawing.FontStyle]::Bold, [System.Drawing.GraphicsUnit]::Pixel)
    $format = New-Object System.Drawing.StringFormat
    $format.Alignment = [System.Drawing.StringAlignment]::Center
    $format.LineAlignment = [System.Drawing.StringAlignment]::Center
    $glyphBrush = New-Object System.Drawing.SolidBrush($brand)
    $g.DrawString($si, $glyphFont, $glyphBrush, (New-Object System.Drawing.RectangleF([single]($cx - $side / 2), [single]($top + $side * 0.02), [single]$side, [single]$side)), $format)
    $glyphFont.Dispose(); $format.Dispose(); $glyphBrush.Dispose()

    Add-Text $g ("English  " + [char]0x2192 + "  $sinhala") 'Nirmala UI' (8 * $u) ([System.Drawing.FontStyle]::Regular) ([System.Drawing.Color]::White) $cx ($top + $side + 8 * $u) $width

    $g.Dispose()
    $bitmap.Save((Join-Path $out $name), [System.Drawing.Imaging.ImageFormat]::Png)
    $bitmap.Dispose()
    Write-Host "  $name"
}

Write-Host "Writing Store images to $out"
Save-Hero 'hero-1920x1080.png' 1920 1080
Save-Hero 'hero-3840x2160.png' 3840 2160
Save-Art 'poster-720x1080.png' 720 1080
Save-Art 'poster-1440x2160.png' 1440 2160
Save-Art 'boxart-1080x1080.png' 1080 1080
Save-Art 'boxart-2160x2160.png' 2160 2160
Save-Tile 'tile-300x300.png' 300
Save-Tile 'tile-150x150.png' 150
Save-Tile 'tile-71x71.png' 71
Write-Host 'Done.'
