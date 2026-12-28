# Isolated process, temporary build, no game or administrator rights required.
$ErrorActionPreference = 'Stop'
$framework = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$dir = Join-Path $env:TEMP ([guid]::NewGuid().ToString())
New-Item -ItemType Directory -Path $dir | Out-Null
Push-Location (Split-Path $PSScriptRoot)
try {
    $references = @(
        'System.Management.dll', 'System.Web.Extensions.dll',
        'System.IO.Compression.dll', 'System.IO.Compression.FileSystem.dll',
        'lib\webview2\Microsoft.Web.WebView2.Core.dll', 'lib\webview2\Microsoft.Web.WebView2.WinForms.dll',
        "$framework\WPF\UIAutomationClient.dll", "$framework\WPF\UIAutomationTypes.dll", "$framework\WPF\WindowsBase.dll"
    ) | ForEach-Object { "-reference:$_" }
    & "$framework\csc.exe" -nologo -platform:x64 -unsafe -define:TEST -main:AffinityTest @references "-out:$dir\AffinityTest.exe" src\*.cs tests\AffinityTest.cs
    if ($LASTEXITCODE) { throw '出帧线程测试编译失败' }
    & "$dir\AffinityTest.exe"
    if ($LASTEXITCODE) { throw '出帧线程回归失败' }
} finally {
    Pop-Location
    if (Test-Path -LiteralPath "$dir\AffinityTest.exe") { Remove-Item -LiteralPath "$dir\AffinityTest.exe" }
    [IO.Directory]::Delete($dir)
}
