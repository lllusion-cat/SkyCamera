param([string]$VcVars = '', [string]$OutputDirectory = '', [switch]$ProtocolFixture)
$ErrorActionPreference = 'Stop'
if (!$VcVars) { $VcVars = Get-ChildItem 'C:/Program Files/Microsoft Visual Studio/*/*/VC/Auxiliary/Build/vcvars64.bat' | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName }
if (!$VcVars) { throw '需要 Visual Studio C++ x64 桌面开发工具。' }
if (!$OutputDirectory) { $OutputDirectory = Join-Path $PSScriptRoot 'bin' }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$source = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../SkyTool/WpfApp1/Core/Camera/ReShade/SkyCameraReShadeAddon.cpp'))
$headers = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../ThirdParty/ReShade/include'))
$addon = Join-Path $OutputDirectory 'SkyCamera.ReShade.addon64'
if ($ProtocolFixture) {
    $source = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../../SkyTool/WpfApp1/Core/Camera/ReShade/ReShadeProtocolFixture.cpp'))
    $addon = Join-Path $OutputDirectory 'SkyCamera.ReShade.ProtocolFixture.exe'
}
# .addon64 是官方 x64 后缀；同时产出用户要求的 .addon，部署时只装其中一个。
# 仅在 ASCII 路径的 VS 初始化脚本中使用 cmd；源码路径由 PowerShell 原生 Unicode 参数传递。
$compilerEnvironment = & cmd.exe /d /c "call `"$VcVars`" >nul && set"
if ($LASTEXITCODE -ne 0) { throw 'MSVC 环境初始化失败。' }
foreach ($line in $compilerEnvironment) {
    $separator = $line.IndexOf('=')
    if ($separator -gt 0) { [Environment]::SetEnvironmentVariable($line.Substring(0, $separator), $line.Substring($separator + 1), 'Process') }
}
$compilerArguments = @('/nologo','/std:c++17','/utf-8','/EHsc','/O2','/MT',"/I$headers",$source,"/Fo$OutputDirectory/$(if($ProtocolFixture){'fixture'}else{'addon'}).obj")
if (!$ProtocolFixture) { $compilerArguments += '/LD' }
$compilerArguments += @('/link',"/OUT:$addon", "/IMPLIB:$OutputDirectory/addon.lib",'/MACHINE:X64')
& cl.exe @compilerArguments
if ($LASTEXITCODE -ne 0) { throw 'ReShade Add-on 编译失败。' }
if (!$ProtocolFixture) { Copy-Item -LiteralPath $addon -Destination (Join-Path $OutputDirectory 'SkyCamera.ReShade.addon') -Force }
Write-Output $addon
