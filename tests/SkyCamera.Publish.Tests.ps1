$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../Skycamera'))
$fixture = Join-Path $projectRoot ('.build-temp/publication-tests-' + [guid]::NewGuid().ToString('N'))
$checks = 0
function Check([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw ('Publication regression: ' + $Message) }
    $script:checks++
    Write-Output ('PASS ' + $Message)
}
try {
    New-Item -ItemType Directory -Path (Join-Path $fixture 'Update.Contracts') -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $projectRoot 'prune-publications.ps1') -Destination $fixture
    Copy-Item -LiteralPath (Join-Path $projectRoot 'Update.Contracts/ProcessImagePath.cs') -Destination (Join-Path $fixture 'Update.Contracts')
    $root = Join-Path $fixture 'publish'
    New-Item -ItemType Directory -Path (Join-Path $root 'packages'),(Join-Path $root '.updates/pending'),(Join-Path $root 'updater') -Force | Out-Null
    @{Schema=1; ReleaseId='r1'; Version='0.8.7'} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $root 'active.json')
    ConvertTo-Json 'r1' | Set-Content -LiteralPath (Join-Path $root 'updater/active.json')
    @{Stage='Checking'; CandidateRelease='r2'; PreviousRelease='r1'} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $root '.updates/pending/journal.json')
    Set-Content -LiteralPath (Join-Path $root 'user-settings.json') -Value 'preserve user data'
    foreach ($number in 1..5) {
        $id = 'r' + $number
        $release = Join-Path $root ('releases/' + $id)
        $updater = Join-Path $root ('updater/' + $id)
        $feed = Join-Path $root ('github-assets/' + $id)
        New-Item -ItemType Directory -Path $release,$updater,$feed -Force | Out-Null
        @{ReleaseId=$id; Version='0.8.7'} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $release 'release.json')
        Set-Content -LiteralPath (Join-Path $release 'SkyCamera.exe') -Value $id
        Set-Content -LiteralPath (Join-Path $updater 'SkyCamera.Updater.exe') -Value $id
        Set-Content -LiteralPath (Join-Path $feed 'version.json') -Value $id
        $package = Join-Path $root ('packages/SkyCamera-' + $id + '-update.zip')
        Set-Content -LiteralPath $package -Value $id
        Set-Content -LiteralPath ($package + '.sha256') -Value $id
        $time = [DateTime]::UtcNow.AddMinutes(-10 + $number)
        (Get-Item -LiteralPath (Join-Path $release 'release.json')).LastWriteTimeUtc = $time
        (Get-Item -LiteralPath $updater).LastWriteTimeUtc = $time
        (Get-Item -LiteralPath $feed).LastWriteTimeUtc = $time
        (Get-Item -LiteralPath $package).LastWriteTimeUtc = $time
    }
    $prune = Join-Path $fixture 'prune-publications.ps1'
    & $prune -WhatIf
    Check (@(Get-ChildItem -LiteralPath (Join-Path $root 'releases') -Directory).Count -eq 5) 'WhatIf leaves all releases intact'
    & $prune
    Check (Test-Path -LiteralPath (Join-Path $root 'releases/r1')) 'old active release is protected'
    Check (Test-Path -LiteralPath (Join-Path $root 'releases/r2')) 'unfinished update candidate is protected'
    Check (!(Test-Path -LiteralPath (Join-Path $root 'releases/r3'))) 'unreferenced old release is removed'
    Check ((Test-Path -LiteralPath (Join-Path $root 'releases/r4')) -and (Test-Path -LiteralPath (Join-Path $root 'releases/r5'))) 'two recent rollback releases are retained'
    Check (@(Get-ChildItem -LiteralPath (Join-Path $root 'updater') -Directory).Count -eq 3) 'three updater versions remain'
    Check (Test-Path -LiteralPath (Join-Path $root 'updater/r1')) 'old active updater is protected'
    Check (@(Get-ChildItem -LiteralPath (Join-Path $root 'packages') -Filter '*.zip').Count -eq 3) 'three offline packages remain'
    Check (@(Get-ChildItem -LiteralPath (Join-Path $root 'packages') -Filter '*.sha256').Count -eq 3) 'removed packages lose their matching checksums'
    Check (@(Get-ChildItem -LiteralPath (Join-Path $root 'github-assets') -Directory).Count -eq 3) 'three online publication asset sets remain'
    @{Stage='Completed'; CandidateRelease='r2'; PreviousRelease='r1'} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $root '.updates/pending/journal.json')
    & $prune -PublicationRoot $root -ArchiveDirectory (Join-Path $root 'packages')
    Check (@(Get-ChildItem -LiteralPath (Join-Path $root 'releases') -Directory).Count -eq 3) 'completed transactions release historical protection'
    Check ((Get-Content -LiteralPath (Join-Path $root 'user-settings.json') -Raw).Trim() -eq 'preserve user data') 'installation user files are preserved'
    @{Schema=99; ReleaseId='r1'} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $root 'active.json')
    $rejected = $false
    try { & $prune } catch { $rejected = $true }
    Check $rejected 'invalid active manifest stops cleanup'
    Check (!(Test-Path -LiteralPath (Join-Path $fixture 'publish-modular'))) 'maintenance does not recreate the former directory'
    Write-Output ('Publication checks passed: ' + $checks)
} finally {
    $resolvedFixture = [IO.Path]::GetFullPath($fixture)
    $allowed = [IO.Path]::GetFullPath((Join-Path $projectRoot '.build-temp')) + [IO.Path]::DirectorySeparatorChar
    if (!$resolvedFixture.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)) { throw 'Fixture escaped test workspace.' }
    if (Test-Path -LiteralPath $resolvedFixture) { Remove-Item -LiteralPath $resolvedFixture -Recurse -Force }
}
