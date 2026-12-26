$ErrorActionPreference = 'Stop'
$recordCompiler = Get-ChildItem 'C:/Program Files/Microsoft Visual Studio/*/*/VC/Tools/MSVC/*/bin/Hostx64/x64/ml64.exe' |
    Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
if (!$recordCompiler) { throw 'MSVC x64 assembler is required to regenerate the recording hook.' }
$recordRoot = Join-Path $PSScriptRoot '../SkyTool/WpfApp1/Core/Camera'
$recordObj = Join-Path $PSScriptRoot '../diagnostics/sky-camera/recording-hook.obj'
Push-Location $recordRoot
try {
    # ml64's command-line path handling is ANSI; use relative ASCII arguments.
    $recordObjArgument = [IO.Path]::GetRelativePath((Get-Location).Path,[IO.Path]::GetFullPath($recordObj))
    & $recordCompiler /nologo /c "/Fo$recordObjArgument" 'CameraRecordingHook.asm'
    if ($LASTEXITCODE) { throw 'Recording hook assembly failed' }
} finally { Pop-Location }
$recordBytes = [IO.File]::ReadAllBytes($recordObj)
function U16([int]$p) { [BitConverter]::ToUInt16($recordBytes,$p) }
function U32([int]$p) { [BitConverter]::ToUInt32($recordBytes,$p) }
$recordSection = $null
for ($recordIndex=0; $recordIndex -lt (U16 2); $recordIndex++) {
    $recordAt = 20+(U16 16)+40*$recordIndex
    $recordName = [Text.Encoding]::ASCII.GetString($recordBytes,$recordAt,8).Trim([char]0)
    if ($recordName.StartsWith('.text')) {
        if ((U16 ($recordAt+32)) -ne 0) { throw 'Hook must have no relocations' }
        $recordSection = @{ Size=(U32 ($recordAt+16)); Raw=(U32 ($recordAt+20)) }
    }
}
if (!$recordSection -or $recordSection.Size -gt 4096) { throw 'Invalid hook code section' }
$recordSymbols = @{}
$recordSymbolTable = U32 8
$recordSymbolCount = U32 12
$recordStrings = $recordSymbolTable+18*$recordSymbolCount
for ($recordIndex=0; $recordIndex -lt $recordSymbolCount; $recordIndex++) {
    $recordAt = $recordSymbolTable+18*$recordIndex
    if ((U32 $recordAt) -eq 0) {
        $recordNameAt = $recordStrings+(U32 ($recordAt+4)); $recordEnd=$recordNameAt
        while ($recordBytes[$recordEnd]) { $recordEnd++ }
        $recordName=[Text.Encoding]::ASCII.GetString($recordBytes,$recordNameAt,$recordEnd-$recordNameAt)
    } else { $recordName=[Text.Encoding]::ASCII.GetString($recordBytes,$recordAt,8).Trim([char]0) }
    $recordSymbols[$recordName]=U32 ($recordAt+8)
    $recordIndex += $recordBytes[$recordAt+17]
}
foreach ($recordName in @('record_fps','record_limit','record_stop','record_exit','record_render','record_bitrate','record_result','record_duration','record_progress','record_saving')) {
    if (!$recordSymbols.ContainsKey($recordName)) { throw "Missing symbol $recordName" }
}
$recordHex=[Convert]::ToHexString($recordBytes,$recordSection.Raw,$recordSection.Size)
$recordSource=@"
// Generated from CameraRecordingHook.asm by Skycamera/build-recording-hook.ps1.
using System;
namespace InfiniteEnergy.Camera;
internal static class CameraRecordingNativeCode
{
    internal const int Fps = $($recordSymbols.record_fps), Limit = $($recordSymbols.record_limit), Stop = $($recordSymbols.record_stop), Exit = $($recordSymbols.record_exit), Render = $($recordSymbols.record_render), Bitrate = $($recordSymbols.record_bitrate), Result = $($recordSymbols.record_result);
    internal const int Duration = $($recordSymbols.record_duration), Progress = $($recordSymbols.record_progress), Saving = $($recordSymbols.record_saving);
    internal static byte[] Bytes => Convert.FromHexString("$recordHex");
}
"@
[IO.File]::WriteAllText((Join-Path $recordRoot 'CameraRecordingNativeCode.cs'),$recordSource)
Write-Output "Recording hook regenerated: $($recordSection.Size) bytes"
