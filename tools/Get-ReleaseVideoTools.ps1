param([Parameter(Mandatory)][string]$Destination, [string]$ArchivePath = '')
$ErrorActionPreference = 'Stop'
# Pin the exact distribution used by the tested local 0.9.13.0 build.
$url = 'https://www.gyan.dev/ffmpeg/builds/packages/ffmpeg-9.1-essentials_build.zip'
$sha256 = 'b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd'
$Destination = [IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
if (!$ArchivePath) {
    $ArchivePath = Join-Path $Destination 'ffmpeg-9.1-essentials_build.zip'
    if (!(Test-Path -LiteralPath $ArchivePath)) {
        Invoke-WebRequest $url -OutFile ($ArchivePath + '.partial') -TimeoutSec 300 -MaximumRetryCount 3 -RetryIntervalSec 3
        if ((Get-FileHash ($ArchivePath + '.partial')).Hash -ine $sha256) { throw 'FFmpeg archive checksum mismatch.' }
        Move-Item -LiteralPath ($ArchivePath + '.partial') -Destination $ArchivePath
    }
}
if ((Get-FileHash -LiteralPath $ArchivePath).Hash -ine $sha256) { throw 'FFmpeg archive checksum mismatch.' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [IO.Compression.ZipFile]::OpenRead($ArchivePath)
try {
    $prefix = 'ffmpeg-9.1-essentials_build/'
    foreach ($relative in @('bin/ffmpeg.exe','bin/ffprobe.exe','LICENSE','README.txt')) {
        $entry = $zip.GetEntry($prefix + $relative)
        if (!$entry) { throw "Missing distribution file: $relative" }
        $output = Join-Path $Destination $relative
        New-Item -ItemType Directory -Path (Split-Path $output -Parent) -Force | Out-Null
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $output, $true)
    }
} finally { $zip.Dispose() }
Write-Output (Join-Path $Destination 'bin')
