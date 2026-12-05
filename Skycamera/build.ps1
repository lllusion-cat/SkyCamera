param([switch]$SelfContained = $true, [string]$OutputRoot = '', [string]$ArchiveDirectory = '', [string]$GitHubRepository = 'lllusion-cat/SkyCamera-Update', [string]$PreviousOssManifest = '', [string]$GitHubTag = '')
$ErrorActionPreference = 'Stop'
if (!$SelfContained) { throw '模块化发布需要自带运行环境，请保留 SelfContained。' }
$nativeMonitor = Join-Path $PSScriptRoot 'native/SkyCamera.Monitor.dll'
$nativeMonitorSource = Join-Path $PSScriptRoot '../SkyTool/WpfApp1/Core/Camera/CameraMonitorNative.cpp'
if (!(Test-Path -LiteralPath $nativeMonitor) -or (Get-Item $nativeMonitorSource).LastWriteTimeUtc -gt (Get-Item $nativeMonitor).LastWriteTimeUtc) {
    & (Join-Path $PSScriptRoot 'build-monitor-native.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Native monitor build failed' }
}
$cameraProject = Join-Path $PSScriptRoot 'WpfApp1/WpfApp1.csproj'
$cameraVersion = ([xml](Get-Content -LiteralPath $cameraProject -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$releaseId = $cameraVersion + '-' + [guid]::NewGuid().ToString('N')
$cameraStaging = Join-Path $PSScriptRoot ('.build-temp/SkyCamera-publish-' + [guid]::NewGuid().ToString('N'))
$artifactDirectory = Join-Path $cameraStaging 'artifacts'
if (!$OutputRoot) { $OutputRoot = Join-Path $PSScriptRoot 'publish' }
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
if (!$ArchiveDirectory) { $ArchiveDirectory = Join-Path $OutputRoot 'packages' }
New-Item -ItemType Directory -Path $ArchiveDirectory -Force | Out-Null
$appStaging = Join-Path $cameraStaging 'app'
$installStaging = Join-Path $cameraStaging 'install'
$updaterStaging = Join-Path $installStaging ('updater/' + $releaseId)
$launcherStaging = Join-Path $cameraStaging 'launcher'
New-Item -ItemType Directory -Path $appStaging,$installStaging,$updaterStaging,$launcherStaging -Force | Out-Null
& dotnet publish $cameraProject -c Release -r win-x64 --self-contained true --artifacts-path $artifactDirectory '-p:PublishSingleFile=false' '-p:PublishTrimmed=false' '-p:DebugType=None' '-p:DebugSymbols=false' -o $appStaging --nologo
if ($LASTEXITCODE -ne 0) { throw "SkyCamera publish failed: $LASTEXITCODE" }
& dotnet publish (Join-Path $PSScriptRoot 'HealthCheck/SkyCamera.HealthCheck.csproj') -c Release -r win-x64 --self-contained true --artifacts-path $artifactDirectory '-p:PublishSingleFile=false' '-p:PublishTrimmed=false' '-p:DebugType=None' '-p:DebugSymbols=false' -o $appStaging --nologo
if ($LASTEXITCODE -ne 0) { throw "Candidate health probe publish failed: $LASTEXITCODE" }
foreach ($document in @('README.md','CHANGELOG.md','COMPATIBILITY.md')) { Copy-Item -LiteralPath (Join-Path $PSScriptRoot $document) -Destination $appStaging }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ThirdParty') -Destination $appStaging -Recurse
$files = @(Get-ChildItem -LiteralPath $appStaging -File -Recurse | Sort-Object FullName | ForEach-Object {
    [ordered]@{ Path = [IO.Path]::GetRelativePath($appStaging,$_.FullName).Replace('\','/'); Length = $_.Length; Sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
})
[ordered]@{ Schema = 1; ReleaseId = $releaseId; Version = $cameraVersion; EntryPoint = 'SkyCamera.exe'; Files = $files } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $appStaging 'release.json') -Encoding utf8
$updateArchive = Join-Path $ArchiveDirectory ('SkyCamera-' + $releaseId + '-update.zip')
Compress-Archive -Path (Join-Path $appStaging '*') -DestinationPath $updateArchive
& dotnet publish (Join-Path $PSScriptRoot 'Updater/SkyCamera.Updater.csproj') -c Release -r win-x64 --self-contained true --artifacts-path $artifactDirectory '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' '-p:EnableCompressionInSingleFile=true' '-p:PublishTrimmed=false' '-p:DebugType=None' '-p:DebugSymbols=false' -o $updaterStaging --nologo
if ($LASTEXITCODE -ne 0) { throw "Updater publish failed: $LASTEXITCODE" }
& dotnet publish (Join-Path $PSScriptRoot 'Launcher/SkyCamera.Launcher.csproj') -c Release -r win-x64 --self-contained true --artifacts-path $artifactDirectory '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' '-p:EnableCompressionInSingleFile=true' '-p:PublishTrimmed=false' '-p:DebugType=None' '-p:DebugSymbols=false' -o $launcherStaging --nologo
if ($LASTEXITCODE -ne 0) { throw "Launcher publish failed: $LASTEXITCODE" }
Copy-Item -LiteralPath (Join-Path $launcherStaging 'SkyCamera.exe') -Destination $installStaging
ConvertTo-Json $releaseId | Set-Content -LiteralPath (Join-Path $installStaging 'updater/active.json') -Encoding utf8
$updateSource = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'updates/update-source.example.json') -Raw | ConvertFrom-Json
$updateSource.ManifestUrl = 'https://github.com/' + $GitHubRepository + '/releases/latest/download/version.json'
$updateSource | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $installStaging 'update-source.json') -Encoding utf8
& (Join-Path $updaterStaging 'SkyCamera.Updater.exe') --install $updateArchive --root $installStaging --no-launch
if ($LASTEXITCODE -ne 0) { throw "Independent install/health check failed: $LASTEXITCODE. Artifacts retained at $cameraStaging" }
# Package only the clean installation, never packages, logs or history from OutputRoot.
$cameraArchive = Join-Path $ArchiveDirectory ('SkyCamera-' + $cameraVersion + '-win-x64.zip')
Compress-Archive -Path (Join-Path $installStaging '*') -DestinationPath $cameraArchive -Force
foreach ($archive in @($cameraArchive,$updateArchive)) {
    ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($archive)) | Set-Content -LiteralPath ($archive + '.sha256') -Encoding ascii
}
$ossOutput = Join-Path $OutputRoot ('github-assets/' + $releaseId)
New-Item -ItemType Directory -Path (Split-Path -Parent $ossOutput) -Force | Out-Null
& (Join-Path $PSScriptRoot 'export-oss-release.ps1') -ReleaseDirectory (Join-Path $installStaging ('releases/' + $releaseId)) -FullUpdatePackage $updateArchive -OutputDirectory $ossOutput -Repository $GitHubRepository -Tag $GitHubTag -PreviousManifest $PreviousOssManifest
if ($LASTEXITCODE -ne 0) { throw 'OSS publication asset generation failed.' }
if (Test-Path -LiteralPath (Join-Path $OutputRoot 'active.json')) {
    # Keep the stable launcher in place. Only an independent process installs application DLLs.
    $installedLauncher = Join-Path $OutputRoot 'SkyCamera.exe'
    $stagedLauncher = Join-Path $installStaging 'SkyCamera.exe'
    if ((Get-FileHash -LiteralPath $installedLauncher -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath $stagedLauncher -Algorithm SHA256).Hash) {
        throw "Stable launcher changed; use the complete installation ZIP in a new directory: $cameraArchive"
    }
    $installedUpdater = Join-Path $OutputRoot ('updater/' + $releaseId)
    if (Test-Path -LiteralPath $installedUpdater) { throw "Updater release already exists: $installedUpdater" }
    Copy-Item -LiteralPath $updaterStaging -Destination $installedUpdater -Recurse
    & (Join-Path $installedUpdater 'SkyCamera.Updater.exe') --install $updateArchive --root $OutputRoot --no-launch
    if ($LASTEXITCODE -ne 0) { throw "Independent publish update failed: $LASTEXITCODE" }
    $updaterPointer = Join-Path $OutputRoot ('updater/active-' + [guid]::NewGuid().ToString('N') + '.tmp')
    ConvertTo-Json $releaseId | Set-Content -LiteralPath $updaterPointer -Encoding utf8
    [IO.File]::Move($updaterPointer, (Join-Path $OutputRoot 'updater/active.json'), $true)
    $installedSource = Join-Path $OutputRoot 'update-source.json'
    if (!(Test-Path -LiteralPath $installedSource)) { Copy-Item -LiteralPath (Join-Path $installStaging 'update-source.json') -Destination $installedSource }
} else {
    # Archive/OSS generation may already have created OutputRoot. Do not mix with legacy files.
    $unexpected = @(Get-ChildItem -LiteralPath $OutputRoot -Force | Where-Object { $_.Name -notin @('packages','github-assets') })
    if ($unexpected.Count -gt 0) { throw "Output contains an old installation; migrate it before building: $OutputRoot" }
    foreach ($item in Get-ChildItem -LiteralPath $installStaging -Force) { Move-Item -LiteralPath $item.FullName -Destination $OutputRoot }
}
Write-Output (Join-Path $OutputRoot 'SkyCamera.exe')
Write-Output $cameraArchive
Write-Output $updateArchive
& (Join-Path $PSScriptRoot 'prune-publications.ps1') -Keep 3 -PublicationRoot $OutputRoot -ArchiveDirectory $ArchiveDirectory
# Clean only the fresh, verified project-local build directory, never arbitrary output paths.
$resolvedStaging = [IO.Path]::GetFullPath($cameraStaging)
$stagingParent = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '.build-temp')) + [IO.Path]::DirectorySeparatorChar
if (!$resolvedStaging.StartsWith($stagingParent,[StringComparison]::OrdinalIgnoreCase)) { throw 'Staging cleanup escaped workspace.' }
Remove-Item -LiteralPath $resolvedStaging -Recurse -Force
