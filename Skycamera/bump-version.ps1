param(
    [ValidateSet('Patch','Build','Minor','Major')][string]$Part = 'Patch',
    [switch]$ReadOnly,
    [string]$VersionFile = (Join-Path $PSScriptRoot 'Version.props')
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'versioning.ps1')
$VersionFile = [IO.Path]::GetFullPath($VersionFile)
$versionLock = Enter-SkyCameraVersionLock $VersionFile
try {
    if ($ReadOnly) { Read-SkyCameraVersion $VersionFile }
    else { Update-SkyCameraVersion $VersionFile $Part }
} finally { $versionLock.Dispose() }
