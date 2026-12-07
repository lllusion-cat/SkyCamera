$ErrorActionPreference = 'Stop'
$dlss5Tests = Join-Path (Split-Path $PSScriptRoot -Parent) 'tests/SkyCamera.Dlss5.Tests/SkyCamera.Dlss5.Tests.csproj'
& dotnet run --project $dlss5Tests -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "DLSS5 deployment checks failed: $LASTEXITCODE" }
$imageToolsTests = Join-Path (Split-Path $PSScriptRoot -Parent) 'tests/SkyCamera.ImageTools.Tests/SkyCamera.ImageTools.Tests.csproj'
& dotnet run --project $imageToolsTests -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "Image repair and ReShade protocol checks failed: $LASTEXITCODE" }
$cameraTests = Join-Path (Split-Path $PSScriptRoot -Parent) 'tests/SkyCamera.Tests/SkyCamera.Tests.csproj'
& dotnet run --project $cameraTests -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "SkyCamera tests failed: $LASTEXITCODE" }
$updaterTests = Join-Path (Split-Path $PSScriptRoot -Parent) 'tests/SkyCamera.Updater.Tests/SkyCamera.Updater.Tests.csproj'
& dotnet run --project $updaterTests -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "SkyCamera updater tests failed: $LASTEXITCODE" }
$onlineTests = Join-Path (Split-Path $PSScriptRoot -Parent) 'tests/SkyCamera.Update.Client.Tests/SkyCamera.Update.Client.Tests.csproj'
& dotnet run --project $onlineTests -c Release --nologo
if ($LASTEXITCODE -ne 0) { throw "SkyCamera OSS incremental tests failed: $LASTEXITCODE" }
& (Join-Path (Split-Path $PSScriptRoot -Parent) 'tests/SkyCamera.Publish.Tests.ps1')
& (Join-Path (Split-Path $PSScriptRoot -Parent) 'tests/SkyCamera.Versioning.Tests.ps1')
& (Join-Path (Split-Path $PSScriptRoot -Parent) 'tests/SkyCamera.Release.Workflow.Tests.ps1')
