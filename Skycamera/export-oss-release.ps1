param(
    [Parameter(Mandatory)][string]$ReleaseDirectory,
    [Parameter(Mandatory)][string]$FullUpdatePackage,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [string]$Repository = 'lllusion-cat/SkyCamera-Update',
    [string]$Tag = '',
    [string]$PreviousManifest = ''
)
$ErrorActionPreference = 'Stop'
if ($Repository -notmatch '^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$') { throw 'Repository must be OWNER/REPO.' }
$manifest = Get-Content -LiteralPath (Join-Path $ReleaseDirectory 'release.json') -Raw | ConvertFrom-Json
if (!$Tag) { $Tag = 'v' + $manifest.Version + '-' + $manifest.ReleaseId.Split('-')[-1].Substring(0,8) }
if ($Tag -notmatch '^[A-Za-z0-9_.-]+$') { throw 'Invalid release tag.' }
if (Test-Path -LiteralPath $OutputDirectory) { throw 'OutputDirectory already exists; use a fresh directory.' }
New-Item -ItemType Directory -Path $OutputDirectory | Out-Null
$base = 'https://github.com/' + $Repository + '/releases/download/' + $Tag + '/'
$previous = @{}
if ($PreviousManifest) {
    $records = @(Get-Content -LiteralPath $PreviousManifest -Raw | ConvertFrom-Json)
    foreach ($record in $records) { foreach ($file in $record.SkyCamera.Files) { $previous[$file.Sha256] = $file.Url } }
}
$remoteFiles = @()
foreach ($file in $manifest.Files) {
    $source = Join-Path $ReleaseDirectory $file.Path
    $hash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
    if ($hash -ne $file.Sha256 -or (Get-Item -LiteralPath $source).Length -ne $file.Length) { throw ('Release file failed verification: ' + $file.Path) }
    $asset = 'file-' + $file.Sha256.ToLowerInvariant() + '.bin'
    if ($previous.ContainsKey($file.Sha256)) { $url = $previous[$file.Sha256] }
    else {
        $url = $base + $asset
        $destination = Join-Path $OutputDirectory $asset
        if (!(Test-Path -LiteralPath $destination)) { Copy-Item -LiteralPath $source -Destination $destination }
    }
    $remoteFiles += [ordered]@{ Path=$file.Path; Length=$file.Length; Sha256=$file.Sha256; Url=$url }
}
$packageName = 'SkyCamera-' + $manifest.ReleaseId + '-update.zip'
Copy-Item -LiteralPath $FullUpdatePackage -Destination (Join-Path $OutputDirectory $packageName)
$record = [ordered]@{
    PubTime=[DateTime]::UtcNow.ToString('o'); PacketName=[IO.Path]::GetFileNameWithoutExtension($packageName)
    Hash=(Get-FileHash -LiteralPath $FullUpdatePackage -Algorithm SHA256).Hash
    Version=$manifest.Version; Url=($base + $packageName)
    SkyCamera=[ordered]@{ Schema=1; ApplicationId='SkyCamera'; ReleaseId=$manifest.ReleaseId; Version=$manifest.Version; EntryPoint='SkyCamera.exe'; MinimumUpdaterProtocol=1; Files=$remoteFiles }
}
ConvertTo-Json -InputObject @($record) -Depth 12 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'version.json') -Encoding utf8
$updateSource = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'updates/update-source.example.json') -Raw | ConvertFrom-Json
$updateSource.ManifestUrl = 'https://github.com/' + $Repository + '/releases/latest/download/version.json'
$updateSource | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'update-source.example.json') -Encoding utf8
Write-Output ('OSS assets: ' + $OutputDirectory)
if ($Repository -eq 'OWNER/REPO') { Write-Warning 'Repository is a placeholder. Regenerate with -Repository before uploading assets.' }
