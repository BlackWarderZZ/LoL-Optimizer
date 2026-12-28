# Builds everything a GitHub release needs into release\<version>\:
#   LoL-Optimize-<version>.zip          the program folder; the in-app updater downloads this
#   LoL-Optimize-<version>.zip.sha256   its SHA-256; the updater refuses a zip without a matching hash
#   LoL-Optimize-Setup-<version>.exe    the installer, for first installs
# Usage: .\release.ps1  then: gh release create v<version> release\<version>\* --repo BlackWarderZZ/LoL-Optimizer --title ... --notes ...
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    & .\installer\build.ps1 -Release
    $version = (Get-Item dist\LoL-Optimize.exe).VersionInfo.FileVersion -replace '\.0$', ''
    if (-not (Select-String -Path src\ui\index.html -SimpleMatch "v: `"$version`"" -Quiet)) { throw "CHANGES in src\ui\index.html has no entry for $version" }
    $out = Join-Path 'release' $version
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    New-Item -ItemType Directory -Force $out | Out-Null

    $stage = Join-Path $out 'stage'
    New-Item -ItemType Directory -Force $stage | Out-Null
    Copy-Item dist\LoL-Optimize.exe, dist\*.dll, dist\LICENSE.txt $stage
    $zip = Join-Path $out "LoL-Optimize-$version.zip"
    Compress-Archive -Path "$stage\*" -DestinationPath $zip -CompressionLevel Optimal
    Remove-Item $stage -Recurse -Force

    $hash = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$zip.sha256", "$hash  LoL-Optimize-$version.zip`n", (New-Object Text.UTF8Encoding $false))
    Move-Item "dist\LoL-Optimize-Setup-$version.exe" $out -Force

    Get-ChildItem $out | ForEach-Object { '{0,-36} {1,9:N0} KB' -f $_.Name, ($_.Length / 1KB) }
    "sha256 $hash"
} finally { Pop-Location }
