param([string]$Compiler,[string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$cameraRoot = Join-Path $PSScriptRoot '../SkyTool/WpfApp1/Core/Camera'
if (!$Compiler) {
    $Compiler = Get-ChildItem 'C:/Program Files/Microsoft Visual Studio/*/*/VC/Tools/MSVC/*/bin/Hostx64/x64/cl.exe' |
        Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
}
if (!$Compiler) { throw 'MSVC x64 compiler is required to regenerate the native renderer helper.' }
$cameraBuild = if($OutputDirectory){[IO.Path]::GetFullPath($OutputDirectory)}else{Join-Path $PSScriptRoot '../diagnostics/sky-camera'}
New-Item -ItemType Directory -Path $cameraBuild -Force | Out-Null
$cameraObj = Join-Path $cameraBuild 'subject-native.obj'
$cameraDll = Join-Path $cameraBuild 'subject-native.dll'
& $Compiler /nologo /c /O2 /Oi /GS- /GR- /EHs-c- /Zl "/Fo:$cameraObj" (Join-Path $cameraRoot 'CameraSubjectNative.cpp')
if ($LASTEXITCODE) { throw 'Native renderer helper compilation failed' }
& (Join-Path (Split-Path $Compiler) 'link.exe') /nologo /dll /noentry /nodefaultlib /fixed /dynamicbase:no /merge:.rdata=.text "/out:$cameraDll" $cameraObj
if ($LASTEXITCODE) { throw 'Native renderer helper linking failed' }
$cameraBytes = [IO.File]::ReadAllBytes($cameraDll)
function U16([int]$p) { [BitConverter]::ToUInt16($cameraBytes,$p) }
function U32([int]$p) { [BitConverter]::ToUInt32($cameraBytes,$p) }
$cameraPe = U32 0x3c
$cameraOptional = $cameraPe+24
if ((U16 $cameraOptional) -ne 0x20b -or (U32 ($cameraOptional+120)) -ne 0 -or (U32 ($cameraOptional+152)) -ne 0) {
    throw 'Helper must have no imports or base relocations'
}
$cameraSections = $cameraOptional+(U16 ($cameraPe+20))
$cameraText = $null
for ($cameraIndex=0; $cameraIndex -lt (U16 ($cameraPe+6)); $cameraIndex++) {
    $cameraAt=$cameraSections+40*$cameraIndex
    $cameraName=[Text.Encoding]::ASCII.GetString($cameraBytes,$cameraAt,8).Trim([char]0)
    if ($cameraName -eq '.text') { $cameraText=@{Rva=(U32 ($cameraAt+12)); Size=(U32 ($cameraAt+8)); Raw=(U32 ($cameraAt+20))} }
}
function Offset([int]$rva) {
    if ($rva -lt $cameraText.Rva -or $rva -ge $cameraText.Rva+$cameraText.Size) { throw 'Reference outside native code section' }
    $cameraText.Raw+$rva-$cameraText.Rva
}
$cameraExport=Offset (U32 ($cameraOptional+112))
$cameraNames=Offset (U32 ($cameraExport+32))
$cameraOrdinals=Offset (U32 ($cameraExport+36))
$cameraFunctions=Offset (U32 ($cameraExport+28))
$cameraSymbols=@{}
for ($cameraIndex=0; $cameraIndex -lt (U32 ($cameraExport+24)); $cameraIndex++) {
    $cameraNameAt=Offset (U32 ($cameraNames+4*$cameraIndex)); $cameraEnd=$cameraNameAt
    while ($cameraBytes[$cameraEnd]) { $cameraEnd++ }
    $cameraName=[Text.Encoding]::ASCII.GetString($cameraBytes,$cameraNameAt,$cameraEnd-$cameraNameAt)
    $cameraOrdinal=U16 ($cameraOrdinals+2*$cameraIndex)
    $cameraSymbols[$cameraName]=(U32 ($cameraFunctions+4*$cameraOrdinal))-$cameraText.Rva
}
$cameraBase64=[Convert]::ToBase64String($cameraBytes,$cameraText.Raw,$cameraText.Size)
if (512 + $cameraText.Size -gt 16384) { throw 'Native renderer helper exceeds the separate 16384-byte executable region' }
$cameraSource=@"
// Generated from CameraSubjectNative.cpp by Skycamera/build-subject-native.ps1.
using System;
namespace InfiniteEnergy.Camera;
internal static class CameraSubjectNativeCode
{
    internal const int CodeBytes = 16384;
    internal const int Observe = $($cameraSymbols.SubjectObserve);
    internal const int Uniform = $($cameraSymbols.SubjectUniform);
    internal const int Stencil = $($cameraSymbols.SubjectStencil);
    internal const int Coverage = $($cameraSymbols.SubjectCoverage);
    internal const int PropSelected = $($cameraSymbols.SubjectPropSelected);
    internal const int PropUpdate = $($cameraSymbols.SubjectPropUpdate);
    internal static byte[] Bytes => Convert.FromBase64String("$cameraBase64");
}
"@
[IO.File]::WriteAllText((Join-Path $cameraRoot 'CameraSubjectNativeCode.cs'),$cameraSource)
Write-Output "Native helper regenerated: $($cameraText.Size) bytes"
