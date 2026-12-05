# Shared helpers. Only the top-level build or bump command may allocate a version.
function Read-SkyCameraVersionDocument([string]$VersionFile) {
    [xml]$document = Get-Content -LiteralPath $VersionFile -Raw -ErrorAction Stop
    $nodes = $document.SelectNodes('/Project/PropertyGroup/SkyCameraProductVersion')
    if ($nodes.Count -ne 1) { throw 'Version.props must contain exactly one product-version node.' }
    $null = ConvertTo-SkyCameraVersion $nodes[0].InnerText.Trim()
    return $document
}

function ConvertTo-SkyCameraVersion([string]$Value) {
    if ($Value -cnotmatch '^(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})\.(0|[1-9][0-9]{0,4})$') {
        throw "Version must be Major.Minor.Patch.Build: $Value"
    }
    [version]$parsed = $Value
    if (@($parsed.Major, $parsed.Minor, $parsed.Build, $parsed.Revision | Where-Object { $_ -gt 65534 }).Count) {
        throw 'Version components must be between 0 and 65534.'
    }
    return $parsed
}

function Read-SkyCameraVersion([string]$VersionFile) {
    $document = Read-SkyCameraVersionDocument $VersionFile
    return $document.SelectSingleNode('/Project/PropertyGroup/SkyCameraProductVersion').InnerText.Trim()
}

function Enter-SkyCameraVersionLock([string]$VersionFile) {
    try {
        return [IO.File]::Open("$VersionFile.lock", [IO.FileMode]::OpenOrCreate,
            [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    } catch [IO.IOException] {
        throw 'Another SkyCamera build or version change is active. Retry after it finishes.'
    }
}

# Caller must hold Enter-SkyCameraVersionLock for this file until the build completes.
function Update-SkyCameraVersion([string]$VersionFile, [string]$Part = 'Patch') {
    $document = Read-SkyCameraVersionDocument $VersionFile
    $node = $document.SelectSingleNode('/Project/PropertyGroup/SkyCameraProductVersion')
    [int[]]$numbers = $node.InnerText.Trim().Split('.')
    $index = switch ($Part) {
        'Major' { 0 }
        'Minor' { 1 }
        'Patch' { 2 }
        'Build' { 3 }
        default { throw "Unsupported version component: $Part" }
    }
    if ($numbers[$index] -ge 65534) { throw 'Version component limit reached; choose a stage upgrade explicitly.' }
    $numbers[$index]++
    for ($i = $index + 1; $i -lt 4; $i++) { $numbers[$i] = 0 }
    $next = $numbers -join '.'
    $node.InnerText = $next
    $temporary = "$VersionFile.$([guid]::NewGuid().ToString('N')).tmp"
    try {
        $document.Save($temporary)
        [IO.File]::Move($temporary, $VersionFile, $true)
    } finally {
        if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary -Force }
    }
    return $next
}

function Assert-SkyCameraAssemblyVersion([string]$Path, [string]$Expected) {
    $null = ConvertTo-SkyCameraVersion $Expected
    $assembly = [Reflection.AssemblyName]::GetAssemblyName($Path).Version.ToString(4)
    $file = [Diagnostics.FileVersionInfo]::GetVersionInfo($Path)
    if ($assembly -cne $Expected -or $file.FileVersion -cne $Expected -or $file.ProductVersion -cne $Expected) {
        throw "Version mismatch in ${Path}: assembly=$assembly, file=$($file.FileVersion), product=$($file.ProductVersion), expected=$Expected"
    }
}
