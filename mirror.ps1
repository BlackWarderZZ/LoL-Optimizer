# Copies a published release to the `mirror` branch, which jsDelivr serves to people who cannot reach GitHub.
# The branch holds one commit that is replaced every time. The working tree and the current branch are not touched.
# Usage: .\mirror.ps1 1.1.1       (after gh release create)
param([Parameter(Mandatory)][string]$Version)
$ErrorActionPreference = 'Stop'
$repo = 'BlackWarderZZ/LoL-Optimizer'
Push-Location $PSScriptRoot
try {
    $zip = "LoL-Optimize-$Version.zip"
    $release = gh api "repos/$repo/releases/tags/v$Version" | ConvertFrom-Json
    if ($LASTEXITCODE) { throw "没有找到发布 v$Version" }
    $asset = $release.assets | Where-Object name -eq $zip
    $local = (Get-FileHash "release\$Version\$zip" -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($asset.digest -ne "sha256:$local") { throw "本地 $zip 与 GitHub 上的不一致" }

    $feed = [ordered]@{
        tag_name = $release.tag_name; draft = $false; prerelease = $false; body = $release.body; html_url = $release.html_url
        assets = @($release.assets | Where-Object name -like "$zip*" | ForEach-Object { [ordered]@{ name = $_.name; size = $_.size; digest = $_.digest; browser_download_url = $_.browser_download_url } })
    }
    $json = Join-Path $env:TEMP "latest-$PID.json"
    [IO.File]::WriteAllText($json, ($feed | ConvertTo-Json -Depth 5), (New-Object Text.UTF8Encoding $false))
    $tree = @(
        @('latest.json', $json), @($zip, "release\$Version\$zip"), @("$zip.sha256", "release\$Version\$zip.sha256"), @('LoL-Optimize.zip', "release\$Version\$zip")
    ) | ForEach-Object { $blob = git hash-object -w --no-filters $_[1]; if ($LASTEXITCODE) { throw 'git hash-object 失败' }; "100644 blob $blob`t$($_[0])" }
    Remove-Item $json
    # Through a file: Windows PowerShell adds a byte order mark to piped text.
    $list = Join-Path $env:TEMP "mirror-$PID.txt"
    [IO.File]::WriteAllText($list, ($tree -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
    $id = cmd /c "git mktree < `"$list`""
    Remove-Item $list
    if (-not $id) { throw 'git mktree 失败' }
    $commit = git commit-tree $id -m "Mirror of $Version"
    if ($LASTEXITCODE) { throw 'git commit-tree 失败' }
    # Only replace the mirror we have already seen. Never overwrite a concurrent release.
    $previous = git rev-parse --verify refs/remotes/origin/mirror
    if ($LASTEXITCODE) { throw '请先获取 origin/mirror 并核对当前镜像版本' }
    git push "--force-with-lease=refs/heads/mirror:$previous" origin "${commit}:refs/heads/mirror"
    if ($LASTEXITCODE) { throw '推送失败' }
    foreach ($file in 'latest.json', 'LoL-Optimize.zip', $zip, "$zip.sha256") {
        $answer = Invoke-RestMethod "https://purge.jsdelivr.net/gh/$repo@mirror/$file"
        "$file  purge: $($answer.status)"
    }
} finally { Pop-Location }
