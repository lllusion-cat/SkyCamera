param([string]$Version='1.0.0.0',[string]$Baseline='0.9.13.0',[Parameter(Mandatory)][string]$WorkRoot)
$ErrorActionPreference='Stop'
New-Item -ItemType Directory -Path $WorkRoot -Force|Out-Null
$WorkRoot=[IO.Path]::GetFullPath($WorkRoot)
$repo='lllusion-cat/SkyCamera-Update'
$headers=@{'User-Agent'='SkyCamera-Public-Smoke/1.0';Accept='application/vnd.github+json'}
function Get-PublicZip([string]$ProductVersion){
    $release=Invoke-RestMethod "https://api.github.com/repos/$repo/releases/tags/v$ProductVersion" -Headers $headers -MaximumRetryCount 3
    $asset=@($release.assets|Where-Object name -CEQ "SkyCamera-$ProductVersion-win-x64.zip")
    if($asset.Count -ne 1 -or $release.draft){throw 'Public archive missing'}
    $path=Join-Path $WorkRoot $asset[0].name
    Invoke-WebRequest $asset[0].browser_download_url -Headers $headers -OutFile $path -TimeoutSec 300 -MaximumRetryCount 3
    if((Get-Item $path).Length -ne $asset[0].size -or 'sha256:'+(Get-FileHash $path).Hash.ToLowerInvariant() -cne $asset[0].digest){throw 'Anonymous ZIP digest mismatch'}
    return $path
}
$baselineZip=Get-PublicZip $Baseline
$currentZip=Get-PublicZip $Version
$install=Join-Path $WorkRoot 'upgrade'
Expand-Archive -LiteralPath $baselineZip -DestinationPath $install
$active=Get-Content "$install/active.json" -Raw|ConvertFrom-Json
$launcher=(Get-FileHash "$install/SkyCamera.exe").Hash
$updater=Get-Content "$install/updater/active.json" -Raw|ConvertFrom-Json
$baselineManifest=Get-Content "$install/releases/$($active.ReleaseId)/release.json" -Raw|ConvertFrom-Json
Invoke-WebRequest "https://github.com/$repo/releases/latest/download/version.json" -Headers $headers -OutFile "$WorkRoot/version.json" -TimeoutSec 60
$target=@(Get-Content "$WorkRoot/version.json" -Raw|ConvertFrom-Json)[0].SkyCamera
if($target.Version -cne $Version){throw 'Unexpected Latest'}
$zip=[IO.Compression.ZipFile]::OpenRead($currentZip)
try{
    foreach($file in $target.Files){
        $entry=$zip.GetEntry(('releases/'+$target.ReleaseId+'/'+$file.Path).Replace('\','/'))
        if(!$entry -or $entry.Length -ne $file.Length){throw "ZIP target length mismatch: $($file.Path)"}
        $stream=$entry.Open();try{$hash=[Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream))}finally{$stream.Dispose()}
        if($hash -ine $file.Sha256){throw "ZIP target hash mismatch: $($file.Path)"}
    }
    if(@($zip.Entries|Where-Object FullName -match '(?i)dlss|basicvsr|CameraStudio|\.(pdb|lib|exp)$').Count){throw 'Removed feature in public ZIP'}
    $depsEntry=$zip.GetEntry('releases/'+$target.ReleaseId+'/SkyCamera.deps.json')
    if(!$depsEntry){throw 'Missing runtime dependency manifest'}
    $reader=[IO.StreamReader]::new($depsEntry.Open())
    try{$deps=$reader.ReadToEnd()|ConvertFrom-Json}finally{$reader.Dispose()}
    foreach($name in @('Client','Client.Core','Common','Protocols.Json')){
        if(!($deps.libraries.PSObject.Properties.Name -contains "Microsoft.AspNetCore.SignalR.$name/10.0.13")){throw "Unpatched published SignalR dependency: $name"}
    }
}finally{$zip.Dispose()}
$project=Join-Path $PSScriptRoot 'SkyCamera.ReleaseSmoke/SkyCamera.ReleaseSmoke.csproj'
$output=Join-Path $WorkRoot 'harness'
dotnet build $project -c Release -o $output
if($LASTEXITCODE -ne 0){throw 'Smoke harness build failed'}
$harness=Join-Path $output 'SkyCamera.ReleaseSmoke.exe'
& $harness download $install "$WorkRoot/download.json" $Version latest
if($LASTEXITCODE -ne 0){throw 'Unmodified client public download failed'}
$download=Get-Content "$WorkRoot/download.json" -Raw|ConvertFrom-Json
$tags=@($download.Requests|ForEach-Object{if($_.Url -match '/releases/download/(v[0-9.]+)/'){$Matches[1]}}|Sort-Object -Unique)
if($tags.Count -ne 1 -or $tags[0] -cne "v$Version"){throw 'Intermediate release requested'}
& "$install/updater/$updater/SkyCamera.Updater.exe" --apply $download.PreparedPath --root $install --no-launch
if($LASTEXITCODE -ne 0){throw 'Previous public updater failed'}
$installed=Get-Content "$install/active.json" -Raw|ConvertFrom-Json
if($installed.ReleaseId -cne $target.ReleaseId){throw 'Wrong installed release'}
foreach($file in $target.Files){$path=Join-Path "$install/releases/$($target.ReleaseId)" $file.Path;if((Get-Item $path).Length -ne $file.Length -or (Get-FileHash $path).Hash -ine $file.Sha256){throw "Installed target mismatch: $($file.Path)"}}
foreach($file in $baselineManifest.Files){$path=Join-Path "$install/releases/$($active.ReleaseId)" $file.Path;if((Get-Item $path).Length -ne $file.Length -or (Get-FileHash $path).Hash -ine $file.Sha256){throw 'Baseline modified'}}
if((Get-FileHash "$install/SkyCamera.exe").Hash -cne $launcher){throw 'Stable launcher changed'}
$journal=@(Get-ChildItem "$install/.updates" -Filter journal.json -Recurse|ForEach-Object{Get-Content $_.FullName -Raw|ConvertFrom-Json}|Where-Object CandidateRelease -CEQ $target.ReleaseId)
if($journal.Count -ne 1 -or $journal[0].Stage -cne 'Completed'){throw 'Incomplete transaction'}
$health=Get-Content "$install/.updates/$($journal[0].TransactionId)/health.json" -Raw|ConvertFrom-Json
if($health -cne $journal[0].TransactionId){throw 'Missing WPF health receipt'}
& $harness current $install "$WorkRoot/current.json" $Version latest
if($LASTEXITCODE -ne 0){throw 'Same-version update incorrectly offered'}
[ordered]@{Passed=$true;Version=$Version;Baseline=$Baseline;ReleaseId=$target.ReleaseId;Anonymous=$true;OriginalClientTransport=$true;PatchedSignalRVersion='10.0.13';CompleteZipHashes=$target.Files.Count;InstalledTargetHashes=$target.Files.Count;BaselineHashes=$baselineManifest.Files.Count;ChangedFiles=$download.ChangedFiles;DownloadBytes=$download.DownloadBytes;NoIntermediateDownloads=$true;PreviousPublicUpdater=$true;StableLauncherUnchanged=$true;CandidateWpfHealth=$true;RelaunchTested=$false;ArchiveSha256=(Get-FileHash $currentZip).Hash.ToLowerInvariant()}|ConvertTo-Json|Set-Content "$WorkRoot/result.json"
'PASS anonymous ZIP and original client incremental upgrade with previous public updater'
