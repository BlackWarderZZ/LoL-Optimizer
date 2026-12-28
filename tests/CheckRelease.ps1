# Run only against trusted, locally built past releases. Never installs or starts the downloaded build.
param(
    [string[]]$From = @('1.1.3'),
    [switch]$Online
)
$ErrorActionPreference = 'Stop'
$oldFeed = $env:LOLOPTIMIZE_UPDATE_FEED
$oldMirrors = $env:LOLOPTIMIZE_UPDATE_MIRRORS
Push-Location (Split-Path $PSScriptRoot)
try {
    $exe = (Resolve-Path dist/LoL-Optimize.exe).Path
    $v = ([version](Get-Item -LiteralPath $exe).VersionInfo.FileVersion).ToString(3)
    $root = Join-Path $PWD "bin/check-release-$([guid]::NewGuid().ToString('N'))"
    New-Item -ItemType Directory -Path $root | Out-Null
    $env:LOLOPTIMIZE_UPDATE_MIRRORS = $null
    $env:LOLOPTIMIZE_UPDATE_FEED = $null
    if (-not $Online) {
        $zip = Get-Item "release/$v/LoL-Optimize-$v.zip"
        $assets = @($zip, (Get-Item "$($zip.FullName).sha256"), (Get-Item "release/$v/LoL-Optimize-Setup-$v.exe")) | ForEach-Object {
            @{ name = $_.Name; size = $_.Length; browser_download_url = ([uri]$_.FullName).AbsoluteUri
               digest = 'sha256:' + (Get-FileHash -LiteralPath $_.FullName).Hash.ToLowerInvariant() }
        }
        $feed = Join-Path $root 'latest.json'
        @{ tag_name = "v$v"; draft = $false; prerelease = $false; assets = $assets; body = 'Update test'; html_url = 'https://github.com/BlackWarderZZ/LoL-Optimizer/releases' } |
            ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $feed -Encoding utf8NoBOM
        $env:LOLOPTIMIZE_UPDATE_FEED = ([uri]$feed).AbsoluteUri
    }
    & "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" -nologo -platform:x64 "-out:$root\CheckRelease.exe" tests\CheckRelease.cs
    if ($LASTEXITCODE) { throw 'Release probe compilation failed' }
    foreach ($prior in $From) {
        if ($prior -notmatch '^\d+\.\d+\.\d+$') { throw 'Invalid previous version' }
        $dir = Join-Path $root $prior
        Expand-Archive -LiteralPath "release/$prior/LoL-Optimize-$prior.zip" -DestinationPath $dir
        & "$root\CheckRelease.exe" "$dir\LoL-Optimize.exe" "$dir\probe" $exe
        if ($LASTEXITCODE) { throw "Update check failed for $prior" }
    }
} finally {
    $env:LOLOPTIMIZE_UPDATE_FEED = $oldFeed
    $env:LOLOPTIMIZE_UPDATE_MIRRORS = $oldMirrors
    Pop-Location
}
