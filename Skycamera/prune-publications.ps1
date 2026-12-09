[CmdletBinding(SupportsShouldProcess)]
param([ValidateRange(3,20)][int]$Keep = 3, [string]$PublicationRoot = '', [string]$ArchiveDirectory = '')
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd([IO.Path]::DirectorySeparatorChar)
if (!$PublicationRoot) { $PublicationRoot = Join-Path $projectRoot 'publish' }
$PublicationRoot = [IO.Path]::GetFullPath($PublicationRoot)
if (!$ArchiveDirectory) { $ArchiveDirectory = Join-Path $PublicationRoot 'packages' }
$ArchiveDirectory = [IO.Path]::GetFullPath($ArchiveDirectory)
$removed = [Collections.Generic.List[object]]::new()
if (!('SkyCamera.Update.ProcessImagePath' -as [type])) { Add-Type -Path (Join-Path $projectRoot 'Update.Contracts/ProcessImagePath.cs') }
$running = @(Get-Process SkyCamera,SkyCamera.Updater -ErrorAction SilentlyContinue | ForEach-Object {
    if (!$_.HasExited) { [SkyCamera.Update.ProcessImagePath]::Read($_.Id) }
})
function Remove-Publication([IO.FileSystemInfo]$Item) {
    $target = [IO.Path]::GetFullPath($Item.FullName)
    # 自定义发布与归档可位于其他磁盘，仅允许清理显式指定根目录的后代。
    $insideApprovedRoot = $false
    foreach ($allowedRoot in @($projectRoot, $PublicationRoot, $ArchiveDirectory)) {
        $allowed = [IO.Path]::GetFullPath($allowedRoot).TrimEnd([IO.Path]::DirectorySeparatorChar)
        if ($allowed -eq [IO.Path]::GetPathRoot($allowed).TrimEnd([IO.Path]::DirectorySeparatorChar)) { continue }
        if ($target.StartsWith($allowed + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { $insideApprovedRoot = $true; break }
    }
    if (!$insideApprovedRoot) { throw ('Cleanup path escaped approved publication roots: ' + $target) }
    if (($Item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw ('Refusing linked publication: ' + $target) }
    if ($Item.PSIsContainer -and @(Get-ChildItem -LiteralPath $target -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count -gt 0) { throw ('Refusing publication containing links: ' + $target) }
    if ($running | Where-Object { $_ -eq $target -or $_.StartsWith($target + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) }) { Write-Warning ('Running publication retained: ' + $target); return }
    if ($PSCmdlet.ShouldProcess($target,'Remove old publication')) {
        $size = if ($Item.PSIsContainer) { (Get-ChildItem -LiteralPath $target -File -Recurse | Measure-Object Length -Sum).Sum } else { $Item.Length }
        if ($Item.PSIsContainer) { Remove-Item -LiteralPath $target -Recurse -Force } else { Remove-Item -LiteralPath $target -Force }
        $removed.Add([ordered]@{ Path=$target; Bytes=$size })
    }
}
Get-ChildItem -LiteralPath $projectRoot -File -Filter 'SkyCamera-*-win-x64.zip' | Where-Object Name -Match '^SkyCamera-\d+\.\d+(?:\.\d+)?-win-x64\.zip$' | Sort-Object { [Version]($_.Name -replace '^SkyCamera-','' -replace '-win-x64.zip$','') } -Descending | Select-Object -Skip $Keep | ForEach-Object { Remove-Publication $_ }
if (Test-Path -LiteralPath (Join-Path $PublicationRoot 'active.json')) {
    $active = Get-Content -LiteralPath (Join-Path $PublicationRoot 'active.json') -Raw | ConvertFrom-Json
    if ($active.Schema -ne 1 -or !$active.ReleaseId) { throw 'Invalid active release; refusing cleanup.' }
    $releases = @(Get-ChildItem -LiteralPath (Join-Path $PublicationRoot 'releases') -Directory | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'release.json') } | Sort-Object { (Get-Item -LiteralPath (Join-Path $_.FullName 'release.json')).LastWriteTimeUtc } -Descending)
    $protected = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    [void]$protected.Add($active.ReleaseId)
    $releases | Where-Object Name -NE $active.ReleaseId | Select-Object -First ($Keep-1) | ForEach-Object { [void]$protected.Add($_.Name) }
    $transactions = Join-Path $PublicationRoot '.updates'
    if (Test-Path -LiteralPath $transactions) {
        foreach ($transaction in Get-ChildItem -LiteralPath $transactions -Directory) {
            $journal = Join-Path $transaction.FullName 'journal.json'
            if (!(Test-Path -LiteralPath $journal)) { continue }
            $state = Get-Content -LiteralPath $journal -Raw | ConvertFrom-Json
            if ($state.Stage -in @('Staged','Checking','Committing')) {
                [void]$protected.Add($state.CandidateRelease)
                if ($state.PreviousRelease) { [void]$protected.Add($state.PreviousRelease) }
            }
        }
    }
    foreach ($release in $releases) {
        $manifest = Get-Content -LiteralPath (Join-Path $release.FullName 'release.json') -Raw | ConvertFrom-Json
        if ($manifest.ReleaseId -ne $release.Name) { throw ('Release identity mismatch: ' + $release.FullName) }
        if (!$protected.Contains($release.Name)) { Remove-Publication $release }
    }
    $updaterRoot = Join-Path $PublicationRoot 'updater'
    $activeUpdater = Get-Content -LiteralPath (Join-Path $updaterRoot 'active.json') -Raw | ConvertFrom-Json
    Get-ChildItem -LiteralPath $updaterRoot -Directory | Where-Object { $_.Name -ne $activeUpdater -and (Test-Path -LiteralPath (Join-Path $_.FullName 'SkyCamera.Updater.exe')) } | Sort-Object LastWriteTimeUtc -Descending | Select-Object -Skip ($Keep-1) | ForEach-Object { Remove-Publication $_ }
}
if (Test-Path -LiteralPath $ArchiveDirectory) {
    foreach ($pattern in @('SkyCamera-*-update.zip','SkyCamera-*-win-x64.zip')) {
        Get-ChildItem -LiteralPath $ArchiveDirectory -File -Filter $pattern | Sort-Object LastWriteTimeUtc -Descending | Select-Object -Skip $Keep | ForEach-Object {
            $sidecar = $_.FullName + '.sha256'; Remove-Publication $_
            if (Test-Path -LiteralPath $sidecar) { Remove-Publication (Get-Item -LiteralPath $sidecar) }
        }
    }
}
$feeds = Join-Path $PublicationRoot 'github-assets'
if (Test-Path -LiteralPath $feeds) { Get-ChildItem -LiteralPath $feeds -Directory | Sort-Object LastWriteTimeUtc -Descending | Select-Object -Skip $Keep | ForEach-Object { Remove-Publication $_ } }
if (!$WhatIfPreference) {
    $audit = Join-Path $projectRoot 'artifacts/publication-cleanup'
    New-Item -ItemType Directory -Force -Path $audit | Out-Null
    ConvertTo-Json -InputObject @($removed.ToArray()) -Depth 5 | Set-Content -LiteralPath (Join-Path $audit ((Get-Date -Format 'yyyyMMdd-HHmmss') + '.json')) -Encoding utf8
    Write-Output ('Removed ' + $removed.Count + ' publications; bytes freed: ' + (($removed | ForEach-Object { $_['Bytes'] } | Measure-Object -Sum).Sum))
}
