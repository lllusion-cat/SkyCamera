$ErrorActionPreference = 'Stop'
$aspectCompiler = Get-ChildItem 'C:/Program Files/Microsoft Visual Studio/*/*/VC/Tools/MSVC/*/bin/Hostx64/x64/ml64.exe' |
    Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
if (!$aspectCompiler) { throw 'MSVC x64 assembler is required to regenerate the photo hook.' }
$aspectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../SkyTool/WpfApp1/Core/Camera'))
$aspectObj = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../diagnostics/sky-camera/aspect-hook.obj'))
Push-Location $aspectRoot
try {
    $aspectRelative = [IO.Path]::GetRelativePath($aspectRoot,$aspectObj)
    & $aspectCompiler /nologo /c "/Fo$aspectRelative" 'CameraAspectHook.asm'
    if ($LASTEXITCODE) { throw 'Photo hook assembly failed' }
} finally { Pop-Location }
$aspectBytes = [IO.File]::ReadAllBytes($aspectObj)
function U16([int]$p) { [BitConverter]::ToUInt16($aspectBytes,$p) }
function U32([int]$p) { [BitConverter]::ToUInt32($aspectBytes,$p) }
$aspectSection = $null
for ($aspectIndex=0; $aspectIndex -lt (U16 2); $aspectIndex++) {
    $aspectAt = 20+(U16 16)+40*$aspectIndex
    $aspectName = [Text.Encoding]::ASCII.GetString($aspectBytes,$aspectAt,8).Trim([char]0)
    if ($aspectName.StartsWith('.text')) {
        if ((U16 ($aspectAt+32)) -ne 0) { throw 'Photo hook must have no relocations' }
        $aspectSection = @{ Size=(U32 ($aspectAt+16)); Raw=(U32 ($aspectAt+20)) }
    }
}
if (!$aspectSection -or $aspectSection.Size -gt 1024) { throw 'Invalid photo hook code section' }
$aspectSymbols = @{}
$aspectSymbolTable = U32 8
$aspectSymbolCount = U32 12
$aspectStrings = $aspectSymbolTable+18*$aspectSymbolCount
for ($aspectIndex=0; $aspectIndex -lt $aspectSymbolCount; $aspectIndex++) {
    $aspectAt = $aspectSymbolTable+18*$aspectIndex
    if ((U32 $aspectAt) -eq 0) {
        $aspectNameAt = $aspectStrings+(U32 ($aspectAt+4)); $aspectEnd=$aspectNameAt
        while ($aspectBytes[$aspectEnd]) { $aspectEnd++ }
        $aspectName=[Text.Encoding]::ASCII.GetString($aspectBytes,$aspectNameAt,$aspectEnd-$aspectNameAt)
    } else { $aspectName=[Text.Encoding]::ASCII.GetString($aspectBytes,$aspectAt,8).Trim([char]0) }
    $aspectSymbols[$aspectName]=U32 ($aspectAt+8)
    $aspectIndex += $aspectBytes[$aspectAt+17]
}
$aspectRequest = $aspectSymbols['request_hook']; $aspectCrop = $aspectSymbols['crop_hook']
if ($null -eq $aspectRequest -or $null -eq $aspectCrop -or $aspectCrop -le $aspectRequest) { throw 'Missing photo symbols' }
$aspectRequestHex=[Convert]::ToHexString($aspectBytes,$aspectSection.Raw+$aspectRequest,$aspectCrop-$aspectRequest)
$aspectCropHex=[Convert]::ToHexString($aspectBytes,$aspectSection.Raw+$aspectCrop,$aspectSection.Size-$aspectCrop)
$aspectFile = Join-Path $aspectRoot 'CameraAspectHookCode.cs'
$aspectSource=[IO.File]::ReadAllText($aspectFile)
$aspectSource=[regex]::Replace($aspectSource,'private const string RequestBytes = "[A-F0-9]+";',('private const string RequestBytes = "'+$aspectRequestHex+'";'))
$aspectSource=[regex]::Replace($aspectSource,'private const string CropBytes = "[A-F0-9]+";',('private const string CropBytes = "'+$aspectCropHex+'";'))
[IO.File]::WriteAllText($aspectFile,$aspectSource)
Write-Output "Photo hook regenerated: $($aspectSection.Size) bytes"
