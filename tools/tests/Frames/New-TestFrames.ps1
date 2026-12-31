# Synthetic full-screen OCR fixtures. Run with pwsh on Windows.
using namespace System.Drawing
using namespace System.Drawing.Drawing2D
using namespace System.Drawing.Imaging
using namespace System.Drawing.Text

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$outPath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../../.qa/frames'))
[IO.Directory]::CreateDirectory($outPath) | Out-Null

function New-CardFrame {
    param([int]$Width, [int]$Height, [int]$Count, [switch]$Changed)
    $unitWidth = [Math]::Min([double]$Width, $Height * 16.0 / 9)
    $offset = ($Width - $unitWidth) / 2
    $names = @('炼狱导管', '珠光护手', '尤里卡', '巨人杀手')
    $centres = switch ($Count) {
        3 { 0.315, 0.5, 0.685 }
        4 { 0.212, 0.404, 0.596, 0.788 }
    }
    $file = "${Width}x${Height}-$Count"
    if ($Changed) {
        $names[0] = '回归基本功'
        $file += '-changed'
    }
    if ($Count -eq 0) { $file = "${Width}x${Height}-blank" }

    $bitmap = [Bitmap]::new($Width, $Height, [PixelFormat]::Format24bppRgb)
    $canvas = [Graphics]::FromImage($bitmap)
    $font = [Font]::new('Microsoft YaHei', $Height * 0.0185, [FontStyle]::Bold, [GraphicsUnit]::Pixel)
    $format = [StringFormat]::new()
    $format.Alignment = $format.LineAlignment = [StringAlignment]::Center
    $gold = [SolidBrush]::new([Color]::FromArgb(246, 228, 181))
    $panel = [SolidBrush]::new([Color]::FromArgb(10, 23, 37))
    $body = [SolidBrush]::new([Color]::FromArgb(85, 103, 117))
    $edge = [Pen]::new([Color]::FromArgb(188, 163, 98), $Height * 0.0018)
    $icon = [Pen]::new([Color]::FromArgb(117, 207, 219), $Height * 0.004)
    try {
        $canvas.Clear([Color]::FromArgb(24, 39, 46))
        $canvas.SmoothingMode = [SmoothingMode]::AntiAlias
        $canvas.TextRenderingHint = [TextRenderingHint]::AntiAliasGridFit
        $cardWidth = $unitWidth * 0.158
        $top = $Height * 0.167
        $cardHeight = $Height * 0.483
        for ($i = 0; $i -lt $Count; $i++) {
            $x = $offset + $centres[$i] * $unitWidth
            $left = $x - $cardWidth / 2
            $canvas.FillRectangle($panel, [single]$left, $top, $cardWidth, $cardHeight)
            $canvas.DrawRectangle($edge, [single]$left, $top, $cardWidth, $cardHeight)

            $r = 0.051 * $Height
            $y = 0.278 * $Height
            $canvas.DrawEllipse($edge, [single]($x - $r), ($y - $r), (2 * $r), (2 * $r))
            $canvas.DrawArc($icon, [single]($x - 0.72 * $r), ($y - 0.72 * $r), (1.44 * $r), (1.44 * $r), (90 * $i), 255)
            $canvas.FillEllipse($gold, [single]($x - 0.24 * $r), ($y - 0.24 * $r), (0.48 * $r), (0.48 * $r))

            $box = [RectangleF]::new($left, $Height * 0.375, $cardWidth, $Height * 0.05)
            $canvas.DrawString($names[$i], $font, $gold, $box, $format)
            $lineY = $Height * 0.463
            foreach ($fraction in 0.76, 0.65, 0.73, 0.53) {
                $lineWidth = $fraction * $cardWidth
                $canvas.FillRectangle($body, [single]($x - $lineWidth / 2), $lineY, $lineWidth, ($Height * 0.006))
                $lineY += 0.025 * $Height
            }
        }
        $path = Join-Path $outPath ($file + '.png')
        $bitmap.Save($path, [ImageFormat]::Png)
        Write-Output $path
        if ($Width -eq 1920 -and $Count -gt 0 -and !$Changed) {
            # Obscure one whole title and both its vertical edges (two for four cards).
            $cover = if ($Count -eq 3) { [Rectangle]::new(790,290,340,340) } else { [Rectangle]::new(218,290,745,340) }
            $canvas.FillRectangle([Brushes]::MidnightBlue,$cover)
            $bitmap.Save((Join-Path $outPath ($file + '-hover.png')), [ImageFormat]::Png)
        }
    } finally {
        foreach ($resource in $icon, $edge, $body, $panel, $gold, $format, $font, $canvas, $bitmap) {
            $resource.Dispose()
        }
    }
}

foreach ($size in @(@(1280, 720), @(1920, 1080), @(2560, 1440), @(3440, 1440))) {
    foreach ($count in 3, 4) {
        New-CardFrame $size[0] $size[1] $count
    }
}
New-CardFrame 1920 1080 0
New-CardFrame 1920 1080 3 -Changed
New-CardFrame 1920 1080 4 -Changed
