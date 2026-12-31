# Independent screen-presence checks. Only local image fixtures are passed
# to the worker. No live window coordinates or capture requests are used.
param(
    [string]$Fixtures = (Join-Path $PSScriptRoot '..\..\.qa'),
    [string]$Exe = (Join-Path $PSScriptRoot 'HexLens.exe')
)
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
$tmp = Join-Path $PSScriptRoot ("scene-" + [Guid]::NewGuid().ToString('N') + '.png')
$demo = Join-Path $Fixtures 'demo.png'
$script:checks = 0

function Assert-Scene([bool]$Condition, [string]$Label) {
    if (!$Condition) { throw "Failed: $Label" }
    $script:checks++
}
function Read-Scene([string]$File) {
    $writer.WriteLine((@{ file = (Resolve-Path -LiteralPath $File).Path } | ConvertTo-Json -Compress))
    $line = $p.StandardOutput.ReadLineAsync()
    if (!$line.Wait(10000) -or !$line.Result) { throw 'Missing worker response' }
    $reply = $line.Result | ConvertFrom-Json
    if ($reply.error) { throw $reply.error }
    return $reply
}
function Measure-Bits([string]$A, [string]$B) {
    $xor = [Convert]::ToUInt64($A, 16) -bxor [Convert]::ToUInt64($B, 16)
    $count = 0
    for ($i=0; $i -lt 64; $i++) { $count += ($xor -shr $i) -band 1 }
    return $count
}
function Set-Variation([string]$File, [scriptblock]$Changes) {
    $bmp = [Drawing.Bitmap]::new((Resolve-Path -LiteralPath $File).Path)
    $canvas = [Drawing.Graphics]::FromImage($bmp)
    try {
        & $Changes $canvas $bmp.Width $bmp.Height
        $bmp.Save($tmp, [Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $canvas.Dispose(); $bmp.Dispose() }
}
try {
    $reference = Read-Scene $demo
    Assert-Scene ($reference.scene -eq 'present' -and $reference.fingerprints.Count -eq 3) 'real card layout'
    for ($i=0; $i -lt 3; $i++) {
        Assert-Scene ($reference.fingerprints[$i] -cmatch '^[0-9A-F]{16}$') "icon $i format"
        for ($j=0; $j -lt $i; $j++) {
            Assert-Scene ((Measure-Bits $reference.fingerprints[$i] $reference.fingerprints[$j]) -ge 9) 'distinct art'
        }
    }
    foreach ($size in '1280x720','1920x1080','2560x1440','3440x1440') {
        foreach ($slots in 3,4) {
            $sample = Read-Scene (Join-Path $Fixtures "frames\$size-$slots.png")
            Assert-Scene ($sample.scene -eq 'present' -and $sample.fingerprints.Count -eq $slots) "$size $slots layout"
            Assert-Scene (@($sample.fingerprints | Where-Object { $_ -cnotmatch '^[0-9A-F]{16}$' }).Count -eq 0) "$size $slots hashes"
        }
    }
    $blank = Read-Scene (Join-Path $Fixtures 'frames\1920x1080-blank.png')
    Assert-Scene ($blank.scene -eq 'absent' -and $blank.fingerprints.Count -eq 0) 'blank'

    # Hide every title, including its background. Names play no role in
    # computing scene or hashes. Hold for consecutive observations.
    Set-Variation $demo {
        param($g,$w,$h)
        $g.FillRectangle([Drawing.Brushes]::Black, 0, [int]($h * .36), $w, [int]($h * .08))
    }
    for ($i=0; $i -lt 8; $i++) {
        $hover = Read-Scene $tmp
        Assert-Scene ($hover.lines.Count -eq 0 -and $hover.scene -eq 'present') "hidden names $i"
        Assert-Scene (($hover.fingerprints -join '/') -ceq ($reference.fingerprints -join '/')) "unchanged art $i"
    }

    # An opaque tooltip hiding a complete card must not make the other
    # positions shift, or replace the missing icon with a fabricated one.
    Set-Variation $demo {
        param($g,$w,$h)
        $g.FillRectangle([Drawing.Brushes]::MidnightBlue, [int]($w*.409), [int]($h*.15), [int]($w*.182), [int]($h*.4))
    }
    $hover = Read-Scene $tmp
    Assert-Scene ($hover.scene -eq 'present' -and $hover.fingerprints.Count -eq 3) 'middle card hidden'
    Assert-Scene ($hover.fingerprints[1] -ceq '' -and $hover.fingerprints[0] -ceq $reference.fingerprints[0] -and
        $hover.fingerprints[2] -ceq $reference.fingerprints[2]) 'occluded slot keeps alignment'
    Set-Variation (Join-Path $Fixtures 'frames\1920x1080-4.png') {
        param($g,$w,$h)
        $g.FillRectangle([Drawing.Brushes]::MidnightBlue, 0, 0, [int]($w*.5), $h)
    }
    $hover = Read-Scene $tmp
    Assert-Scene ($hover.scene -eq 'present' -and $hover.fingerprints.Count -eq 4 -and
        $hover.fingerprints[0] -ceq '' -and $hover.fingerprints[1] -ceq '') 'two of four hidden'
    Set-Variation $demo {
        param($g,$w,$h)
        $g.FillRectangle([Drawing.Brushes]::Black, [int]($w*.44), [int]($h*.21), [int]($w*.12), [int]($h*.14))
    }
    $hover = Read-Scene $tmp
    Assert-Scene ($hover.scene -eq 'present' -and $hover.fingerprints[1] -ceq '') 'covered icon'

    Set-Variation $demo {
        param($g,$w,$h)
        $g.FillRectangle([Drawing.Brushes]::Black, 0, 0, [int]($w*.59), $h)
    }
    $partial = Read-Scene $tmp
    Assert-Scene ($partial.scene -eq 'unknown' -and $partial.fingerprints.Count -eq 0) 'only one card'

    # Retain the game's original scenery and UI, but cover the card rack with
    # a busy field of overlapping lines. This is not a real combat capture.
    Set-Variation $demo {
        param($g,$w,$h)
        $g.FillRectangle([Drawing.Brushes]::MidnightBlue, 0, [int]($h*.15), $w, [int]($h*.55))
        $rng = [Random]::new(22)
        for ($i=0; $i -lt 1500; $i++) {
            $g.DrawLine([Drawing.Pens]::Cornsilk, $rng.Next($w), $rng.Next($h), $rng.Next($w), $rng.Next($h))
        }
    }
    $noise = Read-Scene $tmp
    Assert-Scene ($noise.scene -ne 'present' -and $noise.fingerprints.Count -eq 0) 'unrelated high contrast edges'
    Write-Host "$script:checks scene checks passed"
}
finally {
    $writer.Dispose()
    if (!$p.WaitForExit(1000)) { $p.Kill() }
    $p.Dispose()
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp }
}
