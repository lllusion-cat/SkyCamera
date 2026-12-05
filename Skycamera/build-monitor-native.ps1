$ErrorActionPreference = 'Stop'
$cameraCompiler = Get-ChildItem 'C:/Program Files/Microsoft Visual Studio/*/*/VC/Tools/MSVC/*/bin/Hostx64/x64/cl.exe' | Sort-Object FullName -Descending | Select-Object -First 1 -ExpandProperty FullName
if (!$cameraCompiler) { throw 'MSVC x64 compiler is required to build the GPU monitor.' }
$cameraVc = (Get-Item $cameraCompiler).Directory.Parent.Parent.Parent.FullName
$cameraSdk = (Get-ItemProperty 'HKLM:/SOFTWARE/Microsoft/Windows Kits/Installed Roots').KitsRoot10
$cameraSdkVersion = Get-ChildItem (Join-Path $cameraSdk 'Include') -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'cppwinrt') } | Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty Name
$cameraOutput = Join-Path $PSScriptRoot 'native'
$cameraIntermediate = Join-Path $PSScriptRoot '../diagnostics/sky-camera/monitor-native'
New-Item -ItemType Directory -Path $cameraOutput,$cameraIntermediate -Force | Out-Null
$cameraIncludes = @('/I' + (Join-Path $cameraVc 'include'))
foreach ($cameraPart in @('um','shared','winrt','cppwinrt','ucrt')) { $cameraIncludes += '/I' + (Join-Path $cameraSdk "Include/$cameraSdkVersion/$cameraPart") }
& $cameraCompiler /nologo /std:c++20 /D_SILENCE_EXPERIMENTAL_COROUTINE_DEPRECATION_WARNINGS /EHsc /O2 /MT /LD /DUNICODE /D_UNICODE $cameraIncludes (Join-Path $PSScriptRoot '../SkyTool/WpfApp1/Core/Camera/CameraMonitorNative.cpp') "/Fo$(Join-Path $cameraIntermediate 'monitor.obj')" /link "/OUT:$(Join-Path $cameraOutput 'SkyCamera.Monitor.dll')" "/IMPLIB:$(Join-Path $cameraIntermediate 'monitor.lib')" "/LIBPATH:$(Join-Path $cameraVc 'lib/x64')" "/LIBPATH:$(Join-Path $cameraSdk "Lib/$cameraSdkVersion/um/x64")" "/LIBPATH:$(Join-Path $cameraSdk "Lib/$cameraSdkVersion/ucrt/x64")" d3d11.lib dxgi.lib d3dcompiler.lib windowsapp.lib user32.lib
if ($LASTEXITCODE) { throw 'GPU monitor native build failed' }
