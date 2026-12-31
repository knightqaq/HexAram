param([switch]$Test, [string]$OutputRoot='dist')
$ErrorActionPreference='Stop'
Set-Location -LiteralPath $PSScriptRoot
$env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.tools'
$env:APPDATA = Join-Path $PSScriptRoot '.tools\appdata'
$env:NUGET_PACKAGES = Join-Path $PSScriptRoot '.tools\packages'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
function Invoke-BuildStep([string[]]$Arguments) {
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {throw "dotnet failed: $Arguments"}
}
& .\tools\ocr\build.ps1
if (!(Test-Path src\hex.ico)){ & .\tools\Icon.ps1 }
if (!(Test-Path data\tips.json)){throw 'Missing data/tips.json'}
if (!(Test-Path data\gear.json)){throw 'Missing data/gear.json'}
if ($Test) {
    & .\tools\tests\Frames\New-TestFrames.ps1
    $demo = Join-Path $PSScriptRoot '.qa\demo.png'
    if (Test-Path -LiteralPath $demo) {
        & .\tools\ocr\test.ps1 -Demo $demo
        & .\tools\ocr\test-scenes.ps1
    } else { & .\tools\ocr\test.ps1 }
    Invoke-BuildStep @('run','--project','tools/tests/GameClient.Tests','-c','Release','-p:UseSharedCompilation=false')
    Invoke-BuildStep @('run','--project','tools/tests/LoadoutClient.Tests','-c','Release','-p:UseSharedCompilation=false')
    Invoke-BuildStep @('run','--project','tools/tests/Comparison.Tests','-c','Release','-p:UseSharedCompilation=false','--','--ocr',$PSScriptRoot)
    & node .\tools\tencent\ranks.test.mjs .qa\tencent-ranks.csv
    if ($LASTEXITCODE -ne 0) {throw 'Tencent rank comparison failed'}
    Invoke-BuildStep @('build','src','-c','Debug','-p:UseSharedCompilation=false')
}
$appDir=Join-Path $OutputRoot 'HexAram'
Invoke-BuildStep @('publish','src','-c','Release','--self-contained','false','-p:UseSharedCompilation=false','-p:DebugType=None','-o',$appDir)
Copy-Item -LiteralPath '.\使用说明.md' -Destination $appDir
if (!(Test-Path -LiteralPath (Join-Path $appDir 'HexLens.exe'))) {throw 'Missing OCR executable'}
$packaged=Join-Path $appDir 'data\HexAram.sqlite'
if ((Get-FileHash -LiteralPath $packaged).Hash -ne (Get-FileHash -LiteralPath '.\data\tencent\16.24\20261230\HexAram.sqlite').Hash) {
    throw 'Packaged SQLite snapshot differs from source'
}
$version=([xml](Get-Content -Raw -LiteralPath 'src\HexAram.csproj')).Project.PropertyGroup.Version
Compress-Archive -LiteralPath $appDir -DestinationPath (Join-Path $OutputRoot "HexAram-$version-win-x64.zip") -Force
Get-ChildItem -LiteralPath $appDir
