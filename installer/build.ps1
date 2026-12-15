# Builds dist\LoL-Optimize.exe, then the Inno Setup installer.
# Default: test installer that installs into <project>\test-install. -Release: Program Files installer.
param([switch]$Release)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
Push-Location $root
try {
    & .\build.ps1
    $iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw '未找到 Inno Setup 6：winget install JRSoftware.InnoSetup --scope user' }
    $flags = @('/Q')
    if ($Release) { $flags += '/DRelease' }
    & $iscc @flags installer\LoLOptimize.iss
    if ($LASTEXITCODE) { throw 'installer build failed' }

    Get-ChildItem dist\*.exe | ForEach-Object {
        '{0,-38} {1,9:N0} KB  {2}' -f $_.Name, ($_.Length / 1KB), (Get-FileHash $_.FullName).Hash
    }
} finally { Pop-Location }
