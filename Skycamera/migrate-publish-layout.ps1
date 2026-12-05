# One-time migration of the former publication layout. Build/update paths use publish only.
param([string]$ResumeAudit = '')
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd([IO.Path]::DirectorySeparatorChar)
$sourceRoot = Join-Path $projectRoot 'publish-modular'
$targetRoot = Join-Path $projectRoot 'publish'
if (!(Test-Path -LiteralPath $sourceRoot)) { Write-Output 'No former publication layout remains.'; exit 0 }
$auditRoot = if ($ResumeAudit) { [IO.Path]::GetFullPath($ResumeAudit) } else { Join-Path $projectRoot ('artifacts/publication-migration/' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N')) }
$auditParent = [IO.Path]::GetFullPath((Join-Path $projectRoot 'artifacts/publication-migration')) + [IO.Path]::DirectorySeparatorChar
if (!$auditRoot.StartsWith($auditParent,[StringComparison]::OrdinalIgnoreCase)) { throw 'Migration audit escaped its workspace.' }
$preparedRoot = if ($ResumeAudit) { $targetRoot } else { Join-Path $auditRoot 'prepared' }
$legacyRoot = Join-Path $auditRoot 'legacy-publish'
$moves = [Collections.Generic.List[object]]::new()
function Assert-PlainTree([string]$Path) {
    $full = [IO.Path]::GetFullPath($Path)
    if (!$full.StartsWith($projectRoot + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { throw ('Path escaped camera workspace: ' + $full) }
    $item = Get-Item -LiteralPath $full -Force
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or @(Get-ChildItem -LiteralPath $full -Recurse -Force | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw ('Refusing linked tree: ' + $full) }
}
function Assert-Stopped {
    foreach ($process in Get-CimInstance Win32_Process) {
        if (!$process.ExecutablePath) { continue }
        foreach ($root in @($sourceRoot,$targetRoot)) {
            if ($process.ExecutablePath.StartsWith($root + '\',[StringComparison]::OrdinalIgnoreCase)) { throw ('Close this publication before migration: ' + $process.ExecutablePath) }
        }
    }
}
function Copy-Verified([string]$Source, [string]$Destination) {
    if (Test-Path -LiteralPath $Destination) {
        if (!$ResumeAudit) { throw ('Migration destination exists: ' + $Destination) }
    } else { Copy-Item -LiteralPath $Source -Destination $Destination -Recurse }
    $files = if ((Get-Item -LiteralPath $Source).PSIsContainer) { @(Get-ChildItem -LiteralPath $Source -Recurse -File -Force) } else { @(Get-Item -LiteralPath $Source) }
    foreach ($file in $files) {
        $copy = if ((Get-Item -LiteralPath $Source).PSIsContainer) { Join-Path $Destination ([IO.Path]::GetRelativePath($Source,$file.FullName)) } else { $Destination }
        if (!(Test-Path -LiteralPath $copy -PathType Leaf) -or (Get-Item -LiteralPath $copy).Length -ne $file.Length -or (Get-FileHash -LiteralPath $copy -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash) { throw ('Migration verification failed: ' + $file.FullName) }
    }
    $moves.Add([ordered]@{Source=$Source; Destination=$Destination; Files=$files.Count; Bytes=($files | Measure-Object Length -Sum).Sum})
}
Assert-PlainTree $sourceRoot
if ($ResumeAudit) { Assert-PlainTree $auditRoot; Assert-PlainTree $legacyRoot }
if (Test-Path -LiteralPath $targetRoot) { Assert-PlainTree $targetRoot }
Assert-Stopped
# Migration must not abandon a pending commit or update download.
foreach ($journal in Get-ChildItem -LiteralPath $sourceRoot -Filter journal.json -File -Recurse -Force) {
    $state = Get-Content -LiteralPath $journal.FullName -Raw | ConvertFrom-Json
    if ($state.Stage -in @('Staged','Checking','Committing')) { throw ('Unfinished update; recover it before migration: ' + $journal.FullName) }
}
$installations = @(Get-ChildItem -LiteralPath $sourceRoot -Directory | Where-Object { Test-Path -LiteralPath (Join-Path $_.FullName 'active.json') } | Sort-Object { (Get-Item -LiteralPath (Join-Path $_.FullName 'active.json')).LastWriteTimeUtc } -Descending)
if ($installations.Count -eq 0) { throw 'No complete installation found.' }
New-Item -ItemType Directory -Path $auditRoot -Force | Out-Null
Copy-Verified $installations[0].FullName $preparedRoot
foreach ($installation in $installations | Select-Object -Skip 1) {
    foreach ($folder in @('releases','updater')) {
        foreach ($version in Get-ChildItem -LiteralPath (Join-Path $installation.FullName $folder) -Directory) {
            $destination = Join-Path $preparedRoot ($folder + '/' + $version.Name)
            if (!$ResumeAudit -and (Test-Path -LiteralPath $destination)) { throw ('Duplicate release requires manual review: ' + $version.Name) }
            Copy-Verified $version.FullName $destination
        }
    }
}
$packages = Join-Path $preparedRoot 'packages'
New-Item -ItemType Directory -Path $packages -Force | Out-Null
foreach ($package in Get-ChildItem -LiteralPath $sourceRoot -File) {
    if ($package.Name -notmatch '^SkyCamera-.+\.zip(?:\.sha256)?$') { throw ('Unknown publication file; refusing to discard: ' + $package.FullName) }
    Copy-Verified $package.FullName (Join-Path $packages $package.Name)
}
$feeds = Join-Path $sourceRoot 'github-assets'
if (Test-Path -LiteralPath $feeds) { Copy-Verified $feeds (Join-Path $preparedRoot 'github-assets') }
$knownDirectories = @($installations.Name) + @('github-assets')
if (@(Get-ChildItem -LiteralPath $sourceRoot -Directory | Where-Object Name -NotIn $knownDirectories).Count) { throw 'Unknown publication directory; refusing to discard.' }
# A current installation may contain local logs/source settings: never discard one as legacy.
if (!$ResumeAudit -and ((Test-Path -LiteralPath (Join-Path $targetRoot 'active.json')) -or (Test-Path -LiteralPath (Join-Path $targetRoot 'SkyCameraLog')))) { throw 'Destination already contains an installation or logs; review before migration.' }
$legacyNames = @('SkyCamera.exe','SkyCamera.Monitor.dll','SkyCamera.pdb','README.md','CHANGELOG.md','COMPATIBILITY.md')
if (!$ResumeAudit -and (Test-Path -LiteralPath $targetRoot)) {
    foreach ($item in Get-ChildItem -LiteralPath $targetRoot -Force) {
        if ($item.PSIsContainer -or ($item.Name -notin $legacyNames -and $item.Name -notmatch '^SkyCamera\.previous-[0-9a-f]+\.exe$')) { throw ('Unknown legacy file; refusing to discard: ' + $item.FullName) }
    }
}
Assert-Stopped
if (!$ResumeAudit) {
    if (Test-Path -LiteralPath $targetRoot) { Move-Item -LiteralPath $targetRoot -Destination $legacyRoot }
    try { Move-Item -LiteralPath $preparedRoot -Destination $targetRoot }
    catch { if ((Test-Path -LiteralPath $legacyRoot) -and !(Test-Path -LiteralPath $targetRoot)) { Move-Item -LiteralPath $legacyRoot -Destination $targetRoot }; throw }
}
# Exercise the real independent startup probe at the relocated installation root.
$active = Get-Content -LiteralPath (Join-Path $targetRoot 'active.json') -Raw | ConvertFrom-Json
$transaction = [guid]::NewGuid().ToString('N')
$transactionFolder = Join-Path $targetRoot ('.updates/' + $transaction)
New-Item -ItemType Directory -Path $transactionFolder -Force | Out-Null
$journal = [ordered]@{TransactionId=$transaction; Stage='Checking'; PreviousRelease=$active.ReleaseId; CandidateRelease=$active.ReleaseId; Error=$null}
$journal | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $transactionFolder 'journal.json') -Encoding utf8
$health = Join-Path $targetRoot ('releases/' + $active.ReleaseId + '/SkyCamera.HealthCheck.exe')
$probeInfo = [Diagnostics.ProcessStartInfo]::new($health)
$probeInfo.UseShellExecute = $false
$probeInfo.CreateNoWindow = $true
$probeInfo.WorkingDirectory = Split-Path -Parent $health
$probeInfo.ArgumentList.Add('--update-health')
$probeInfo.ArgumentList.Add($targetRoot)
$probeInfo.ArgumentList.Add($transaction)
$probe = [Diagnostics.Process]::Start($probeInfo)
if (!$probe.WaitForExit(40000)) { throw 'Relocated startup probe timed out; source retained.' }
$probeExit = $probe.ExitCode
$probe.Dispose()
if ($probeExit -ne 0) {
    $journal.Stage='Failed'; $journal.Error='Relocated startup probe failed.'
    $journal | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $transactionFolder 'journal.json') -Encoding utf8
    throw ('Relocated WPF health check failed with exit code ' + $probeExit + '; source and legacy backup retained.')
}
$receipt = Join-Path $targetRoot ('.updates/' + $transaction + '/health.json')
if (!(Test-Path -LiteralPath $receipt) -or (Get-Content -LiteralPath $receipt -Raw | ConvertFrom-Json) -ne $transaction) { throw 'Relocated WPF health receipt missing; source retained.' }
$journal.Stage='Completed'
$journal | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $transactionFolder 'journal.json') -Encoding utf8
& (Join-Path $projectRoot 'prune-publications.ps1') -Keep 3
Assert-Stopped
Assert-PlainTree $sourceRoot
Remove-Item -LiteralPath $sourceRoot -Recurse -Force
if (Test-Path -LiteralPath $legacyRoot) { Assert-PlainTree $legacyRoot; Remove-Item -LiteralPath $legacyRoot -Recurse -Force }
ConvertTo-Json -InputObject ([ordered]@{Target=$targetRoot; ActiveRelease=$active.ReleaseId; SourceRemoved=!(Test-Path -LiteralPath $sourceRoot); LegacyRemoved=!(Test-Path -LiteralPath $legacyRoot); Copies=$moves.ToArray()}) -Depth 6 | Set-Content -LiteralPath (Join-Path $auditRoot 'result.json') -Encoding utf8
Write-Output ('Migrated and verified: ' + (Join-Path $targetRoot 'SkyCamera.exe'))
Write-Output ('Migration audit: ' + (Join-Path $auditRoot 'result.json'))
