$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../Skycamera'))
$fixture = Join-Path $projectRoot ('.build-temp/versioning-tests-' + [guid]::NewGuid().ToString('N'))
$checks = 0
function Check([bool]$Condition, [string]$Message) {
    if (!$Condition) { throw ('Version regression: ' + $Message) }
    $script:checks++
    Write-Output ('PASS ' + $Message)
}
function Reject([scriptblock]$Operation, [string]$Message) {
    $rejected = $false
    try { & $Operation | Out-Null } catch { $rejected = $true }
    Check $rejected $Message
}
try {
    New-Item -ItemType Directory -Path (Join-Path $fixture 'WpfApp1') -Force | Out-Null
    foreach ($name in @('Version.props','Version.targets','Directory.Build.props','Directory.Build.targets','versioning.ps1','bump-version.ps1','build.ps1')) {
        Copy-Item -LiteralPath (Join-Path $projectRoot $name) -Destination $fixture
    }
    . (Join-Path $fixture 'versioning.ps1')
    $versionFile = Join-Path $fixture 'Version.props'
    function Set-FixtureVersion([string]$Value) {
        [xml]$xml = Get-Content -LiteralPath $versionFile -Raw
        $xml.SelectSingleNode('/Project/PropertyGroup/SkyCameraProductVersion').InnerText = $Value
        $xml.Save($versionFile)
    }
    function Bump([string]$Part = 'Patch') { & (Join-Path $fixture 'bump-version.ps1') -Part $Part }
    Set-FixtureVersion '0.8.7.0'
    Check ((Bump) -ceq '0.8.8.0') 'daily allocation increments Patch exactly once'
    Check ((Bump) -ceq '0.8.9.0') 'next allocation is previous version plus one'
    Check ((& (Join-Path $fixture 'bump-version.ps1') -ReadOnly) -ceq '0.8.9.0') 'read-only command does not allocate a version'
    Set-FixtureVersion '2.3.4.5'
    Check ((Bump 'Build') -ceq '2.3.4.6') 'explicit Build increment preserves the other components'
    Check ((Bump 'Patch') -ceq '2.3.5.0') 'Patch increment clears Build'
    Check ((Bump 'Minor') -ceq '2.4.0.0') 'stage Minor increment clears Patch and Build'
    Check ((Bump 'Major') -ceq '3.0.0.0') 'stage Major increment clears all smaller components'
    foreach ($invalid in @('0.8.7','0.8.*.0','01.2.3.4','1.2.3.4.5','-1.0.0.0','1.2.3.65535','1.2.999999999.0','1.2.3.4-preview')) {
        Set-FixtureVersion $invalid
        Reject { Bump } ('reject invalid source version ' + $invalid)
        [xml]$unchanged = Get-Content -LiteralPath $versionFile -Raw
        Check ($unchanged.Project.PropertyGroup.SkyCameraProductVersion.InnerText -ceq $invalid) 'failed allocation preserves source'
    }
    Set-FixtureVersion '1.2.65534.9'
    Reject { Bump } 'Patch limit never silently advances a development stage'
    Check ((Read-SkyCameraVersion $versionFile) -ceq '1.2.65534.9') 'limit failure preserves all components'
    Set-FixtureVersion '0.8.7.0'
    $held = Enter-SkyCameraVersionLock $versionFile
    try {
        Reject { Bump } 'another allocator cannot change a reserved version'
        Reject { & (Join-Path $fixture 'build.ps1') -BuildOnly } 'a concurrent top-level build fails before allocating'
    } finally { $held.Dispose() }
    Check ((Read-SkyCameraVersion $versionFile) -ceq '0.8.7.0') 'lock rejection consumes no version'
    Reject { & (Join-Path $fixture 'build.ps1') -GitHubTag v0.8.7.0 } 'tagged build cannot allocate another version'
    Reject { & (Join-Path $fixture 'build.ps1') -ReuseVersion -GitHubTag v0.8.7.1 } 'tag must match the reserved version'
    Check ((Read-SkyCameraVersion $versionFile) -ceq '0.8.7.0') 'tag rejection consumes no version'
    Set-Content -LiteralPath (Join-Path $fixture 'WpfApp1/WpfApp1.csproj') -Value '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0-windows</TargetFramework><AssemblyName>SkyCamera</AssemblyName></PropertyGroup></Project>'
    Set-Content -LiteralPath (Join-Path $fixture 'WpfApp1/Fixture.cs') -Value 'public static class Fixture { public const int Value = 1; }'
    $project = Join-Path $fixture 'WpfApp1/WpfApp1.csproj'
    & dotnet build $project -c Release --nologo | Out-Host
    Check ($LASTEXITCODE -eq 0) 'direct SDK build compiles the current reserved version'
    Check ((Read-SkyCameraVersion $versionFile) -ceq '0.8.7.0') 'SDK restore and child build never allocate versions'
    foreach ($expected in @('0.8.8.0','0.8.9.0')) {
        & (Join-Path $fixture 'build.ps1') -BuildOnly | Out-Host
        Check ((Read-SkyCameraVersion $versionFile) -ceq $expected) 'each complete top-level build allocates exactly once'
        Assert-SkyCameraAssemblyVersion (Join-Path $fixture 'WpfApp1/bin/Release/net10.0-windows/SkyCamera.dll') $expected
        Check $true 'assembly, file and informational versions equal the allocated four-part version'
    }
    & (Join-Path $fixture 'build.ps1') -BuildOnly -ReuseVersion | Out-Host
    Check ((Read-SkyCameraVersion $versionFile) -ceq '0.8.9.0') 'retry uses the reserved version without increment'
    $null = Bump 'Minor'
    & (Join-Path $fixture 'build.ps1') -BuildOnly -ReuseVersion -GitHubTag v0.9.0.0 | Out-Host
    Check ((Read-SkyCameraVersion $versionFile) -ceq '0.9.0.0') 'first stage release remains x.y.0.0'
    Assert-SkyCameraAssemblyVersion (Join-Path $fixture 'WpfApp1/bin/Release/net10.0-windows/SkyCamera.dll') '0.9.0.0'
    Reject { Assert-SkyCameraAssemblyVersion (Join-Path $fixture 'WpfApp1/bin/Release/net10.0-windows/SkyCamera.dll') '0.9.1.0' } 'publication verifier rejects mismatched assembly metadata'
    & dotnet msbuild $project -t:ValidateSkyCameraVersion '-p:Version=9.9.9.9' --nologo 2>&1 | Out-Host
    Check ($LASTEXITCODE -ne 0) 'MSBuild rejects conflicting version overrides'
    & dotnet msbuild $project -t:ValidateSkyCameraVersion '-p:SkyCameraProductVersion=1.2.3' --nologo 2>&1 | Out-Host
    Check ($LASTEXITCODE -ne 0) 'MSBuild rejects three-part injected versions'
    foreach ($relative in @('WpfApp1/WpfApp1.csproj','UI/SkyCamera.UI.csproj','Update.Client/SkyCamera.Update.Client.csproj','Update.Contracts/SkyCamera.Update.Contracts.csproj','Updater/SkyCamera.Updater.csproj','HealthCheck/SkyCamera.HealthCheck.csproj','../SkyTool/CameraModules/Sky.Camera.Core/Sky.Camera.Core.csproj')) {
        $values = (& dotnet msbuild (Join-Path $projectRoot $relative) '-p:SkyCameraProductVersion=2.3.4.5' -getProperty:Version,AssemblyVersion,FileVersion,InformationalVersion --nologo | Out-String) | ConvertFrom-Json
        Check ($LASTEXITCODE -eq 0 -and @($values.Properties.PSObject.Properties.Value | Where-Object { $_ -cne '2.3.4.5' }).Count -eq 0) ('frozen version reaches ' + $relative)
    }
    $bootstrap = & dotnet msbuild (Join-Path $projectRoot 'Launcher/SkyCamera.Launcher.csproj') '-p:SkyCameraProductVersion=2.3.4.5' -getProperty:Version --nologo
    Check ($LASTEXITCODE -eq 0 -and $bootstrap.Trim() -ceq '0.8.7.0') 'stable launcher keeps its independent bootstrap identity'
    $contract = & dotnet msbuild (Join-Path $projectRoot 'Update.Contracts/SkyCamera.Update.Contracts.csproj') '-p:SkyCameraBootstrapBuild=true' '-p:SkyCameraProductVersion=2.3.4.5' -getProperty:Version --nologo
    Check ($LASTEXITCODE -eq 0 -and $contract.Trim() -ceq '0.8.7.0') 'bootstrap-bound protocol dependency also keeps a stable identity'
    $global:LASTEXITCODE = 0
    Write-Output ('Versioning checks passed: ' + $checks)
} finally {
    $resolved = [IO.Path]::GetFullPath($fixture)
    $allowed = [IO.Path]::GetFullPath((Join-Path $projectRoot '.build-temp')) + [IO.Path]::DirectorySeparatorChar
    if (!$resolved.StartsWith($allowed, [StringComparison]::OrdinalIgnoreCase)) { throw 'Version fixture escaped workspace.' }
    if (Test-Path -LiteralPath $resolved) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
