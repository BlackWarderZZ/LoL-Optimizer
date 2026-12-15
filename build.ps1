# Builds dist\LoL-Optimize.exe with its WebView2 libraries. Run from anywhere: .\build.ps1
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    $csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    if (-not (Test-Path $csc)) { throw "未找到 .NET Framework 4.x x64 编译器：$csc" }
    New-Item -ItemType Directory -Force dist | Out-Null
    & $csc -nologo -target:winexe -platform:x64 -optimize+ -unsafe `
        -win32icon:assets\LoL-Preloader.ico -win32manifest:src\app.manifest `
        -resource:assets\AppIcon.png,AppIcon.png -resource:src\ui\index.html,ui.html "-reference:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationClient.dll" "-reference:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF\UIAutomationTypes.dll" "-reference:$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF\WindowsBase.dll" `
        "-reference:System.dll,System.Core.dll,System.Drawing.dll,System.Windows.Forms.dll,System.Management.dll,System.Web.Extensions.dll,System.IO.Compression.dll,System.IO.Compression.FileSystem.dll" `
        -reference:lib\webview2\Microsoft.Web.WebView2.Core.dll -reference:lib\webview2\Microsoft.Web.WebView2.WinForms.dll `
        -out:dist\LoL-Optimize.exe src\*.cs
    if ($LASTEXITCODE) { throw '编译失败' }
    # Skip unchanged DLLs: a running copy of the app keeps them locked.
    Get-ChildItem lib\webview2\*.dll | ForEach-Object {
        $target = Join-Path dist $_.Name
        if (-not (Test-Path $target) -or (Get-FileHash $target).Hash -ne (Get-FileHash $_.FullName).Hash) { Copy-Item $_.FullName $target -Force }
    }
    Copy-Item LICENSE dist\LICENSE.txt -Force
    Get-ChildItem dist -File | Where-Object Extension -in '.exe', '.dll' | ForEach-Object { '{0,-40} {1,8:N0} KB' -f $_.Name, ($_.Length / 1KB) }
} finally { Pop-Location }
