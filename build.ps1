param([string]$Output = (Join-Path $env:TEMP 'YanCommercePrintSetup'))

$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$directory = (New-Item -ItemType Directory -Force -Path $Output).FullName
$tests = Join-Path $directory 'SetupTests.exe'
$pilot = Join-Path $directory 'YanCommercePrintSetup.exe'
Push-Location $PSScriptRoot
try {
    $flags = @('/nologo', '/codepage:65001', '/platform:anycpu', '/optimize+', '/resource:YanCommerce.crt,YanCommerce.crt')
    & $compiler @flags /target:exe "/out:$tests" QzSetup.cs SetupTests.cs
    if ($LASTEXITCODE) { throw 'Test compilation failed' }
    & $tests
    if ($LASTEXITCODE) { throw 'Print setup tests failed' }
    & $compiler @flags /target:winexe /win32manifest:app.manifest "/out:$pilot" QzSetup.cs PrintSetup.cs
    if ($LASTEXITCODE) { throw 'Print setup compilation failed' }
    Get-FileHash -Algorithm SHA256 -LiteralPath $pilot
} finally {
    Pop-Location
}
