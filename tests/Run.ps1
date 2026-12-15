param(
    [string]$Game = 'C:\WeGameApps\英雄联盟\Game',
    [switch]$Full,
    [switch]$PanelOnly,
    [string]$Binary = ".\dist\LoL-Optimize.exe"
)
$ErrorActionPreference = 'Stop'
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$dir = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $dir | Out-Null
Push-Location (Split-Path $PSScriptRoot)
try {
    if (-not $PanelOnly -and (Get-Process 'League of Legends','LoL-Preloader','LoL-Optimize' -ErrorAction SilentlyContinue)) {
        throw '请先退出对局和预读器。'
    }
    $exe = (Resolve-Path -LiteralPath $Binary).Path
    (Get-FileHash $exe).Hash
    if ($PanelOnly) {
        & $compiler -nologo -platform:x64 "-out:$dir\Panel.exe" tests\Panel.cs
        if ($LASTEXITCODE) { throw "面板测试编译失败" }
        & "$dir\Panel.exe" $exe $Game
        if ($LASTEXITCODE) { throw "面板回归失败" }
        return
    }
    $refs = "-reference:System.Management.dll,System.Web.Extensions.dll,System.IO.Compression.dll,System.IO.Compression.FileSystem.dll,lib\webview2\Microsoft.Web.WebView2.Core.dll,lib\webview2\Microsoft.Web.WebView2.WinForms.dll"
    & $compiler -nologo -platform:x64 -unsafe -main:Checks $refs -resource:src\ui\index.html,ui.html "-reference:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationClient.dll" "-reference:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationTypes.dll" "-reference:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll" "-out:$dir\Checks.exe" src\*.cs tests\Checks.cs
    if ($LASTEXITCODE) { throw 'Checks 编译失败' }
    & "$dir\Checks.exe" $Game
    if ($LASTEXITCODE) { throw '源码测试失败' }
    & $compiler -nologo -platform:x64 "-out:$dir\Regression.exe" tests\Regression.cs
    if ($LASTEXITCODE) { throw 'Regression 编译失败' }
    $options = @($exe, $Game)
    if ($Full) { $options += 'full' }
    & "$dir\Regression.exe" @options
    if ($LASTEXITCODE) { throw 'EXE 回归失败' }
} finally {
    Pop-Location
    foreach ($name in 'Checks.exe','Regression.exe','Panel.exe') {
        $file = Join-Path $dir $name
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    }
    [IO.Directory]::Delete($dir)
}
