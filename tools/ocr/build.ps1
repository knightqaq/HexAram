param([string]$OutDir = $PSScriptRoot)

$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$winmd = Join-Path $env:WINDIR 'System32\WinMetadata'
$output = [IO.Path]::GetFullPath((Join-Path $OutDir 'HexLens.exe'))
[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output))

$references = @(
    'mscorlib', 'System', 'System.Core', 'System.Drawing', 'System.Web.Extensions',
    'System.Runtime', 'System.Runtime.InteropServices.WindowsRuntime',
    'System.Runtime.WindowsRuntime', 'System.Collections', 'System.ObjectModel'
) | ForEach-Object { "/reference:$framework\$_.dll" }
$references += @('Windows.Foundation', 'Windows.Globalization', 'Windows.Graphics',
    'Windows.Media', 'Windows.Storage') | ForEach-Object { "/reference:$winmd\$_.winmd" }

& "$framework\csc.exe" /nologo /noconfig /nostdlib+ /codepage:65001 /target:exe /platform:x64 /optimize+ "/out:$output" @references (Join-Path $PSScriptRoot 'HexLens.cs')
if ($LASTEXITCODE -ne 0) { throw 'HexLens compilation failed' }
