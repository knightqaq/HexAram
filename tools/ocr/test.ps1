# Offline only. Optionally pass the path to the public Nyx0ra demo image.
param([string]$Demo = '', [string]$Exe = (Join-Path $PSScriptRoot 'HexLens.exe'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$utf8 = [Text.UTF8Encoding]::new($false)
$start = [Diagnostics.ProcessStartInfo]::new($Exe)
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardInput = $true
$start.StandardOutputEncoding = $utf8
$p = [Diagnostics.Process]::Start($start)
$writer = [IO.StreamWriter]::new($p.StandardInput.BaseStream, $utf8)
$writer.AutoFlush = $true
$tmp = Join-Path $PSScriptRoot ("ocr-" + [Guid]::NewGuid().ToString('N') + '.png')

function Invoke-Recognition([hashtable]$Request) {
    $writer.WriteLine(($Request | ConvertTo-Json -Compress))
    $line = $p.StandardOutput.ReadLineAsync()
    if (!$line.Wait(10000)) { throw 'OCR worker timed out' }
    if (!$line.Result) { throw 'Unexpected empty reply' }
    $response = $line.Result | ConvertFrom-Json
    if ($response.error) { throw $response.error }
    return $response
}
function Assert-Cards([string]$File, [int]$Width, [int]$Height, [string[]]$Cards) {
    $reply = Invoke-Recognition @{file=$File}
    $rows = @($reply.lines | Sort-Object x)
    $description = "$Width x $Height, $($Cards.Count) cards"
    Write-Host "$description $($rows.text -join ' | ')"
    if ($rows.Count -ne $Cards.Count) { throw "Wrong card count in $description" }
    $gap = if ($Cards.Count -eq 4) {0.192} else {0.185}
    for ($i=0; $i -lt $rows.Count; $i++) {
        $x = 0.5 + ($i - ($Cards.Count - 1) / 2) * $gap * [Math]::Min(1.0, ($Height * 16.0 / 9 / $Width))
        if ($rows[$i].text -cne $Cards[$i] -or [Math]::Abs($rows[$i].x - $x) -gt 0.01 -or [Math]::Abs($rows[$i].y - 0.4) -gt 0.01) {
            throw "Incorrect name or position for $($Cards[$i]) in $description"
        }
    }
}
function Test-GeneratedCards([int]$Width, [int]$Height, [string[]]$Cards) {
    $image = [Drawing.Bitmap]::new($Width, $Height)
    $g = [Drawing.Graphics]::FromImage($image)
    $font = [Drawing.Font]::new('Microsoft YaHei', [single]($Height * 0.023), [Drawing.FontStyle]::Bold, [Drawing.GraphicsUnit]::Pixel)
    $format = [Drawing.StringFormat]::new()
    try {
        $g.Clear([Drawing.Color]::FromArgb(8,28,44))
        $g.TextRenderingHint = [Drawing.Text.TextRenderingHint]::AntiAliasGridFit
        $format.Alignment = [Drawing.StringAlignment]::Center
        $format.LineAlignment = [Drawing.StringAlignment]::Center
        $ref = [Math]::Min([double]$Width, $Height * 16.0 / 9)
        $gap = if ($Cards.Count -eq 4) {0.192} else {0.185}
        for ($i=0; $i -lt $Cards.Count; $i++) {
            $x = $Width / 2 + ($i - ($Cards.Count - 1) / 2) * $gap * $ref
            $g.DrawString($Cards[$i], $font, [Drawing.Brushes]::LightGoldenrodYellow, [Drawing.PointF]::new($x, 0.4 * $Height), $format)
        }
        $image.Save($tmp, [Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $format.Dispose(); $font.Dispose(); $g.Dispose(); $image.Dispose() }
    Assert-Cards $tmp $Width $Height $Cards
}
try {
    [void](Invoke-Recognition @{probe=$true})
    Test-GeneratedCards 1920 1080 @()
    Test-GeneratedCards 1280 720 @('炼狱导管', '珠光护手', '尤里卡')
    Test-GeneratedCards 1920 1080 @('炼狱导管', '珠光护手', '尤里卡')
    Test-GeneratedCards 1920 1200 @('炼狱导管', '珠光护手', '尤里卡')
    Test-GeneratedCards 1920 1080 @('炼狱导管', '珠光护手', '尤里卡', '巨人杀手')
    Test-GeneratedCards 2560 1440 @('炼狱导管', '珠光护手', '尤里卡', '巨人杀手')
    Test-GeneratedCards 3440 1440 @('炼狱导管', '珠光护手', '尤里卡', '巨人杀手')
    Test-GeneratedCards 3840 2160 @('炼狱导管', '珠光护手', '尤里卡')
    if ($Demo) { Assert-Cards (Resolve-Path -LiteralPath $Demo).Path 2560 1440 @('心灵净化', '暴击律动', '虚幻武器') }
}
finally {
    $writer.Dispose()
    if (!$p.WaitForExit(1000)) { $p.Kill() }
    $p.Dispose()
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp }
}
