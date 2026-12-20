$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'Missing .NET Framework 4.x (64-bit) compiler.' }
Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force -Path build | Out-Null
    & $compiler /nologo /optimize+ /codepage:65001 /target:winexe /out:build\HotBayAssistant-1.7.exe /resource:src\cues.bin,HotBay.Cues src\Desktop.cs src\Motion.cs src\HotBay.cs src\Diagnostics.cs
    if ($LASTEXITCODE) { throw "Build failed ($LASTEXITCODE)" }
    Get-Item build\HotBayAssistant-1.7.exe
} finally {
    Pop-Location
}
