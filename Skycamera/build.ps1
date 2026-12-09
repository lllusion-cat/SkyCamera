param([switch]$SelfContained = $true, [string]$OutputRoot = '', [string]$ArchiveDirectory = '', [string]$GitHubRepository = 'lllusion-cat/SkyCamera-Update', [string]$PreviousOssManifest = '', [string]$GitHubTag = '', [switch]$ReuseVersion, [switch]$BuildOnly, [ValidateSet('Debug','Release')][string]$Configuration = 'Release', [string]$StagingRoot = '', [string]$FfmpegDirectory = '', [string]$OssAssetRoot = '', [string]$VideoModelDirectory = '')
$ErrorActionPreference = 'Stop'
if (!$BuildOnly -and !$SelfContained) { throw '模块化发布需要自带运行环境，请保留 SelfContained。' }
if ($FfmpegDirectory) {
    $FfmpegDirectory = [IO.Path]::GetFullPath($FfmpegDirectory)
    foreach ($tool in @('ffmpeg.exe','ffprobe.exe')) {
        if (!(Test-Path -LiteralPath (Join-Path $FfmpegDirectory $tool) -PathType Leaf)) { throw "Missing video tool: $tool" }
    }
}
if ($VideoModelDirectory) {
    $VideoModelDirectory = [IO.Path]::GetFullPath($VideoModelDirectory)
    foreach ($required in @('RIFE/rife49.onnx')) {
        if (!(Test-Path -LiteralPath (Join-Path $VideoModelDirectory $required))) { throw "Missing bundled video model asset: $required" }
    }
}
. (Join-Path $PSScriptRoot 'versioning.ps1')
$versionFile = Join-Path $PSScriptRoot 'Version.props'
if ($GitHubTag -and !$ReuseVersion) { throw 'Tagged builds must use -ReuseVersion; allocate and commit the version before tagging.' }
# Hold the same lock as manual bumps for the entire graph and publication.
$cameraBuildLock = Enter-SkyCameraVersionLock $versionFile
try {
$cameraVersion = if ($ReuseVersion) { Read-SkyCameraVersion $versionFile } else { Update-SkyCameraVersion $versionFile 'Patch' }
if ($GitHubTag -and $GitHubTag -cne ('v' + $cameraVersion)) { throw 'GitHub tag must exactly match vMajor.Minor.Patch.Build in Version.props.' }
$versionArgument = '-p:SkyCameraProductVersion=' + $cameraVersion
$cameraProject = Join-Path $PSScriptRoot 'WpfApp1/WpfApp1.csproj'
Write-Host ('SkyCamera product version: ' + $cameraVersion)
if ($BuildOnly) {
    & dotnet build $cameraProject -c $Configuration $versionArgument --nologo
    if ($LASTEXITCODE -ne 0) { throw "SkyCamera build failed: $LASTEXITCODE" }
    Assert-SkyCameraAssemblyVersion (Join-Path $PSScriptRoot "WpfApp1/bin/$Configuration/net10.0-windows/SkyCamera.dll") $cameraVersion
    Write-Output $cameraVersion
    return
}
if (!$OutputRoot) { $OutputRoot = Join-Path $PSScriptRoot 'publish' }
$OutputRoot = [IO.Path]::GetFullPath($OutputRoot)
if (!$ArchiveDirectory) { $ArchiveDirectory = Join-Path $OutputRoot 'packages' }
$ArchiveDirectory = [IO.Path]::GetFullPath($ArchiveDirectory)
$cameraArchive = Join-Path $ArchiveDirectory ('SkyCamera-' + $cameraVersion + '-win-x64.zip')
if (Test-Path -LiteralPath $cameraArchive) { throw "A package already uses this version; do not overwrite it: $cameraArchive" }
if (Test-Path -LiteralPath (Join-Path $OutputRoot 'active.json')) {
    $previous = Get-Content -LiteralPath (Join-Path $OutputRoot 'active.json') -Raw | ConvertFrom-Json
    [version]$previousVersion = $previous.Version
    $previousVersion = [version]::new($previousVersion.Major, $previousVersion.Minor, $previousVersion.Build, [Math]::Max(0, $previousVersion.Revision))
    if ([version]$cameraVersion -le $previousVersion) { throw 'The publication already has this or a newer product version. Allocate a new version or retry in a fresh output directory.' }
}
$nativeMonitor = Join-Path $PSScriptRoot 'native/SkyCamera.Monitor.dll'
$nativeMonitorSource = Join-Path $PSScriptRoot '../SkyTool/WpfApp1/Core/Camera/CameraMonitorNative.cpp'
if (!(Test-Path -LiteralPath $nativeMonitor) -or (Get-Item $nativeMonitorSource).LastWriteTimeUtc -gt (Get-Item $nativeMonitor).LastWriteTimeUtc) {
    & (Join-Path $PSScriptRoot 'build-monitor-native.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'Native monitor build failed' }
}
$releaseId = $cameraVersion + '-' + [guid]::NewGuid().ToString('N')
if (!$StagingRoot) { $StagingRoot = Join-Path $PSScriptRoot '.build-temp' }
$StagingRoot = [IO.Path]::GetFullPath($StagingRoot)
$cameraStaging = Join-Path $StagingRoot ('SkyCamera-publish-' + [guid]::NewGuid().ToString('N'))
$artifactDirectory = Join-Path $cameraStaging 'artifacts'
New-Item -ItemType Directory -Path $ArchiveDirectory -Force | Out-Null
$appStaging = Join-Path $cameraStaging 'app'
$installStaging = Join-Path $cameraStaging 'install'
$updaterStaging = Join-Path $installStaging ('updater/' + $releaseId)
$launcherStaging = Join-Path $cameraStaging 'launcher'
New-Item -ItemType Directory -Path $appStaging,$installStaging,$updaterStaging,$launcherStaging -Force | Out-Null
& dotnet publish $cameraProject -c Release -r win-x64 --self-contained true --artifacts-path $artifactDirectory $versionArgument '-p:PublishSingleFile=false' '-p:PublishTrimmed=false' '-p:DebugType=None' '-p:DebugSymbols=false' -o $appStaging --nologo
if ($LASTEXITCODE -ne 0) { throw "SkyCamera publish failed: $LASTEXITCODE" }
& dotnet publish (Join-Path $PSScriptRoot 'HealthCheck/SkyCamera.HealthCheck.csproj') -c Release -r win-x64 --self-contained true --artifacts-path $artifactDirectory $versionArgument '-p:PublishSingleFile=false' '-p:PublishTrimmed=false' '-p:DebugType=None' '-p:DebugSymbols=false' -o $appStaging --nologo
if ($LASTEXITCODE -ne 0) { throw "Candidate health probe publish failed: $LASTEXITCODE" }
foreach ($assembly in @('SkyCamera.dll','SkyCamera.UI.dll','SkyCamera.HealthCheck.dll','SkyCamera.Update.Client.dll','SkyCamera.Update.Contracts.dll','Sky.Camera.Contracts.dll','Sky.Camera.Core.dll','Sky.Camera.Application.dll','Sky.Camera.Services.dll','Sky.Camera.Imaging.dll','Sky.Camera.Video.dll','Sky.Camera.ReShade.dll')) {
    Assert-SkyCameraAssemblyVersion (Join-Path $appStaging $assembly) $cameraVersion
}
foreach ($document in @('README.md','CHANGELOG.md','COMPATIBILITY.md','VERSIONING.md','IMAGE_REPAIR.md','VIDEO_POST.md')) {
    (Get-Content -LiteralPath (Join-Path $PSScriptRoot $document) -Raw).Replace('{{VERSION}}', $cameraVersion) |
        Set-Content -LiteralPath (Join-Path $appStaging $document) -Encoding utf8 -NoNewline
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'ThirdParty') -Destination $appStaging -Recurse
if ($FfmpegDirectory) {
    $videoTools = Join-Path $appStaging 'Tools/ffmpeg'
    New-Item -ItemType Directory -Path $videoTools -Force | Out-Null
    foreach ($tool in @('ffmpeg.exe','ffprobe.exe')) { Copy-Item -LiteralPath (Join-Path $FfmpegDirectory $tool) -Destination $videoTools }
    foreach ($document in @('LICENSE','README.txt')) {
        $toolDocument = Join-Path (Split-Path $FfmpegDirectory -Parent) $document
        if (Test-Path -LiteralPath $toolDocument) { Copy-Item -LiteralPath $toolDocument -Destination $videoTools }
    }
    'FFmpeg is a separate command-line program. Build/source distribution: https://www.gyan.dev/ffmpeg/builds/ . Upstream source: https://ffmpeg.org/download.html . See the included LICENSE and README.txt.' | Set-Content -LiteralPath (Join-Path $videoTools 'SOURCE.txt') -Encoding utf8
}
if ($VideoModelDirectory) {
    $modelAssets = Join-Path $appStaging 'Assets/Models'
    New-Item -ItemType Directory -Path $modelAssets -Force | Out-Null
    New-Item -ItemType Directory -Path (Join-Path $modelAssets 'RIFE') -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $VideoModelDirectory 'RIFE/rife49.onnx') -Destination (Join-Path $modelAssets 'RIFE/rife49.onnx')
}
# 只清理本次新建的应用暂存目录：调试符号和链接库不是运行时依赖。
$resolvedAppStaging = [IO.Path]::GetFullPath($appStaging)
if (![IO.Path]::GetRelativePath($cameraStaging,$resolvedAppStaging).Equals('app')) { throw 'Unexpected application staging directory.' }
Get-ChildItem -LiteralPath $resolvedAppStaging -Recurse -File |
    Where-Object { $_.Extension -in @('.pdb','.lib','.exp') } | Remove-Item -Force
$obsoletePayload = @(Get-ChildItem -LiteralPath $resolvedAppStaging -Recurse -Force |
    Where-Object { $_.Name -match '(?i)dlss|basicvsr' })
if ($obsoletePayload.Count) { throw ('Removed feature assets reappeared in publication: ' + ($obsoletePayload.FullName -join ', ')) }
$files = @(Get-ChildItem -LiteralPath $appStaging -File -Recurse | Sort-Object FullName | ForEach-Object {
    [ordered]@{ Path = [IO.Path]::GetRelativePath($appStaging,$_.FullName).Replace('\','/'); Length = $_.Length; Sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash }
})
[ordered]@{ Schema = 1; ReleaseId = $releaseId; Version = $cameraVersion; EntryPoint = 'SkyCamera.exe'; Files = $files } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $appStaging 'release.json') -Encoding utf8
$updateArchive = Join-Path $ArchiveDirectory ('SkyCamera-' + $releaseId + '-update.zip')
Compress-Archive -Path (Join-Path $appStaging '*') -DestinationPath $updateArchive
& dotnet publish (Join-Path $PSScriptRoot 'Updater/SkyCamera.Updater.csproj') -c Release -r win-x64 --self-contained true --artifacts-path $artifactDirectory $versionArgument '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' '-p:EnableCompressionInSingleFile=true' '-p:PublishTrimmed=false' '-p:DebugType=None' '-p:DebugSymbols=false' -o $updaterStaging --nologo
if ($LASTEXITCODE -ne 0) { throw "Updater publish failed: $LASTEXITCODE" }
$updaterVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $updaterStaging 'SkyCamera.Updater.exe'))
if ($updaterVersion.FileVersion -cne $cameraVersion -or $updaterVersion.ProductVersion -cne $cameraVersion) { throw 'Updater product version mismatch.' }
if (Test-Path -LiteralPath (Join-Path $OutputRoot 'active.json')) {
    # Reuse the installed bootstrap, including its bundled protocol dependencies.
    Copy-Item -LiteralPath (Join-Path $OutputRoot 'SkyCamera.exe') -Destination $installStaging
} else {
    # Keep the bootstrap graph's fixed identities out of application intermediates.
    $bootstrapArtifacts = Join-Path $cameraStaging 'bootstrap-artifacts'
    & dotnet publish (Join-Path $PSScriptRoot 'Launcher/SkyCamera.Launcher.csproj') -c Release -r win-x64 --self-contained true --artifacts-path $bootstrapArtifacts '-p:SkyCameraBootstrapBuild=true' '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' '-p:EnableCompressionInSingleFile=true' '-p:PublishTrimmed=false' '-p:DebugType=None' '-p:DebugSymbols=false' -o $launcherStaging --nologo
    if ($LASTEXITCODE -ne 0) { throw "Launcher publish failed: $LASTEXITCODE" }
    Copy-Item -LiteralPath (Join-Path $launcherStaging 'SkyCamera.exe') -Destination $installStaging
}
ConvertTo-Json $releaseId | Set-Content -LiteralPath (Join-Path $installStaging 'updater/active.json') -Encoding utf8
$updateSource = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'updates/update-source.example.json') -Raw | ConvertFrom-Json
$updateSource.ManifestUrl = 'https://github.com/' + $GitHubRepository + '/releases/latest/download/version.json'
$updateSource | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $installStaging 'update-source.json') -Encoding utf8
& (Join-Path $updaterStaging 'SkyCamera.Updater.exe') --install $updateArchive --root $installStaging --no-launch
if ($LASTEXITCODE -ne 0) { throw "Independent install/health check failed: $LASTEXITCODE. Artifacts retained at $cameraStaging" }
# Package only the clean installation, never packages, logs or history from OutputRoot.
Compress-Archive -Path (Join-Path $installStaging '*') -DestinationPath $cameraArchive
foreach ($archive in @($cameraArchive,$updateArchive)) {
    ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + [IO.Path]::GetFileName($archive)) | Set-Content -LiteralPath ($archive + '.sha256') -Encoding ascii
}
$ossOutput = if ($OssAssetRoot) { Join-Path ([IO.Path]::GetFullPath($OssAssetRoot)) $releaseId } else { Join-Path $OutputRoot ('github-assets/' + $releaseId) }
New-Item -ItemType Directory -Path (Split-Path -Parent $ossOutput) -Force | Out-Null
& (Join-Path $PSScriptRoot 'export-oss-release.ps1') -ReleaseDirectory (Join-Path $installStaging ('releases/' + $releaseId)) -FullUpdatePackage $updateArchive -OutputDirectory $ossOutput -Repository $GitHubRepository -Tag $GitHubTag -PreviousManifest $PreviousOssManifest
if ($LASTEXITCODE -ne 0) { throw 'OSS publication asset generation failed.' }
$ossRecord = @(Get-Content -LiteralPath (Join-Path $ossOutput 'version.json') -Raw | ConvertFrom-Json)[0]
if ($ossRecord.Version -cne $cameraVersion -or $ossRecord.SkyCamera.Version -cne $cameraVersion) { throw 'OSS manifest product version mismatch.' }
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
    New-Item -ItemType Directory -Path $OutputRoot -Force | Out-Null
    $unexpected = @(Get-ChildItem -LiteralPath $OutputRoot -Force | Where-Object { $_.Name -notin @('packages','github-assets') })
    if ($unexpected.Count -gt 0) { throw "Output contains an old installation; migrate it before building: $OutputRoot" }
    foreach ($item in Get-ChildItem -LiteralPath $installStaging -Force) { Move-Item -LiteralPath $item.FullName -Destination $OutputRoot }
}
Write-Output (Join-Path $OutputRoot 'SkyCamera.exe')
Write-Output $cameraArchive
Write-Output $updateArchive
& (Join-Path $PSScriptRoot 'prune-publications.ps1') -Keep 3 -PublicationRoot $OutputRoot -ArchiveDirectory $ArchiveDirectory
# Clean only this fresh GUID directory directly beneath the selected staging root.
$resolvedStaging = [IO.Path]::GetFullPath($cameraStaging)
$stagingParent = $StagingRoot.TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if (!$resolvedStaging.StartsWith($stagingParent,[StringComparison]::OrdinalIgnoreCase)) { throw 'Staging cleanup escaped workspace.' }
Remove-Item -LiteralPath $resolvedStaging -Recurse -Force
} finally { $cameraBuildLock.Dispose() }
