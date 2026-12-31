$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$stream=[IO.File]::Create((Join-Path $PSScriptRoot '..\src\hex.ico'))
$writer=[IO.BinaryWriter]::new($stream)
$sizes=16,24,32,48,64,128,256
$writer.Write([int16]0); $writer.Write([int16]1); $writer.Write([int16]$sizes.Length)
$offset=6+16*$sizes.Length
$buffers=[Collections.ArrayList]::new()
function Add-LogoPolygon([string]$hex, [int[]]$coords) {
    $points=[Drawing.PointF[]]::new($coords.Length/2)
    for($k=0;$k -lt $points.Length;$k++){ $points[$k]=[Drawing.PointF]::new($coords[2*$k],$coords[2*$k+1]) }
    $b=[Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($hex))
    $g.FillPolygon($b,$points)
    $b.Dispose()
}
foreach($s in $sizes){
    $bitmap=[Drawing.Bitmap]::new($s,$s)
    $g=[Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode='AntiAlias'
    $g.ScaleTransform(($s/128.0),($s/128.0))
    Add-LogoPolygon '#61EDCC' (64,0,119,31,119,96,64,128,9,96,9,31)
    Add-LogoPolygon '#0E2430' (64,8,112,35,112,92,64,120,16,92,16,35)
    Add-LogoPolygon '#9FFFE1' (32,35,49,44,49,59,72,46,72,66,49,79,49,94,32,84)
    Add-LogoPolygon '#44DCC4' (96,93,79,84,79,69,56,82,56,62,79,49,79,34,96,44)
    Add-LogoPolygon '#F8D69B' (64,18,71,29,64,40,57,29)
    $ms=[IO.MemoryStream]::new()
    $bitmap.Save($ms,[Drawing.Imaging.ImageFormat]::Png)
    $writer.Write([byte]($s % 256)); $writer.Write([byte]($s % 256))
    $writer.Write([int16]0);$writer.Write([int16]1);$writer.Write([int16]32)
    $writer.Write([int32]$ms.Length);$writer.Write([int32]$offset);$offset+=$ms.Length
    [void]$buffers.Add($ms.ToArray())
    $ms.Dispose();$g.Dispose();$bitmap.Dispose()
}
foreach($data in $buffers){$writer.Write([byte[]]$data)}
$writer.Dispose()
