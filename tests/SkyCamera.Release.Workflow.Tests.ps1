$ErrorActionPreference = 'Stop'
$workflow = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../.github/workflows/release.yml') -Raw
$definition = [regex]::Match($workflow, '(?ms)^          function Read-Api\(.*?(?=^          function Run-Gh)')
if (!$definition.Success) { throw 'Read-Api definition was not found in release.yml.' }
. ([scriptblock]::Create([regex]::Replace($definition.Value, '(?m)^          ', '')))
$headers = @{ Accept = 'application/json' }
# Use the real Invoke-RestMethod against a local HTTP endpoint: mocks that emit
# ordinary arrays miss its single-pipeline-object behavior for JSON arrays.
Add-Type -TypeDefinition @'
using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
public static class SkyCameraReleaseApiFixture
{
    public static (int Port, Task Server) Start()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Task.Run(async () =>
        {
            try
            {
                string[] bodies = { "[]", "[{\"tag_name\":\"v0.8.7-r1\",\"draft\":true}]", "[{\"name\":\"a\"},{\"name\":\"b\"}]", "{\"id\":42}" };
                foreach (var body in bodies)
                {
                    using var client = await listener.AcceptTcpClientAsync();
                    using var stream = client.GetStream();
                    using var reader = new System.IO.StreamReader(stream, Encoding.ASCII, false, 1024, true);
                    while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }
                    byte[] bytes = Encoding.UTF8.GetBytes(body);
                    byte[] header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nConnection: close\r\nContent-Length: " + bytes.Length + "\r\n\r\n");
                    await stream.WriteAsync(header); await stream.WriteAsync(bytes); await stream.FlushAsync();
                }
            }
            finally { listener.Stop(); }
        });
        return (port, server);
    }
}
'@
$fixture = [SkyCameraReleaseApiFixture]::Start()
$url = 'http://127.0.0.1:' + $fixture.Item1 + '/'
$empty = @(Read-Api $url)
if ($empty.Count -ne 0) { throw 'Empty API arrays must enumerate to zero items.' }
$drafts = @(Read-Api $url)
if ($drafts.Count -ne 1 -or @($drafts | Where-Object tag_name -CEQ 'v0.8.7-r1').Count -ne 1) { throw 'Draft lookup must receive a release object rather than a nested array.' }
$assets = @(Read-Api $url)
if ($assets.Count -ne 2 -or $assets[1].name -cne 'b') { throw 'Asset pagination must count individual assets.' }
$metadata = Read-Api $url
if ($metadata.id -ne 42) { throw 'Single-object API responses must remain intact.' }
$fixture.Item2.GetAwaiter().GetResult()
Write-Output '4 release workflow REST-array checks passed'

# Execute the workflow's real tag expression and forward-version guard offline.
$tagExpression = [regex]::Match($workflow, 'if \(\$env:RELEASE_TAG -notmatch ''([^'']+)''\)').Groups[1].Value
if (!$tagExpression) { throw 'Release tag validation was not found.' }
foreach ($tag in @('v0.8.8.0','v1.0.0.0')) {
    if ($tag -cnotmatch $tagExpression) { throw "Four-part tag was rejected: $tag" }
}
foreach ($tag in @('v0.8.8','v0.8.8-r1','v0.8.8.0-r1','v01.2.3.4','v0.8.8.0-preview')) {
    if ($tag -cmatch $tagExpression) { throw "Noncanonical tag was accepted: $tag" }
}
if (!$workflow.Contains('-GitHubTag $env:RELEASE_TAG -ReuseVersion') -or
    !$workflow.Contains('Read-SkyCameraVersion') -or $workflow.Contains('PropertyGroup.Version')) {
    throw 'Tagged CI must consume Version.props without allocating another version.'
}
$guard = [regex]::Match($workflow, '(?ms)^          function Assert-ForwardRelease \{.*?(?=^          Assert-ForwardRelease)')
if (!$guard.Success) { throw 'Forward release guard was not found.' }
. ([scriptblock]::Create([regex]::Replace($guard.Value, '(?m)^          ', '')))
$originalTag = $env:RELEASE_TAG
try {
    function Read-Api([string]$Url, [switch]$AllowMissing) { [pscustomobject]@{tag_name=$script:fixtureLatest} }
    $api='offline://fixture'
    foreach ($old in @('v0.8.7','v0.8.7-r1','v0.8.7.0')) {
        $script:fixtureLatest=$old; $env:RELEASE_TAG='v0.8.8.0'
        Assert-ForwardRelease
    }
    $script:fixtureLatest='v0.8.9.0'; $env:RELEASE_TAG='v0.8.8.0'
    $rejected=$false
    try { Assert-ForwardRelease } catch { $rejected=$true }
    if (!$rejected) { throw 'Latest must never move backward.' }
} finally { $env:RELEASE_TAG=$originalTag }
Write-Output '12 release workflow version checks passed'

# Run the dispatch guard against real Git history, including a forbidden binary change.
$dispatchGuard = [regex]::Match($workflow, '(?ms)^          \$sourceSha =.*?(?=^          \$required =)').Value
if (!$dispatchGuard) { throw 'Pinned CI retry guard was not found.' }
$dispatchGuard = [scriptblock]::Create([regex]::Replace($dispatchGuard, '(?m)^          ', ''))
$savedEvent=$env:GITHUB_EVENT_NAME; $savedSource=$env:DISPATCH_SOURCE; $savedEnv=$env:GITHUB_ENV
$fixtureRoot=Join-Path ([IO.Path]::GetTempPath()) ('skycamera-release-dispatch-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $fixtureRoot | Out-Null
Push-Location $fixtureRoot
try {
    git init --quiet
    git config user.name ReleaseFixture
    git config user.email fixture@example.invalid
    New-Item -ItemType Directory tests | Out-Null
    'original' | Set-Content production.txt
    'original' | Set-Content tests/fixture.txt
    git add .; git commit --quiet -m baseline; git tag v0.8.11.0
    $base=(git rev-parse HEAD).Trim()
    'wait for loaded page' | Set-Content tests/fixture.txt
    git add .; git commit --quiet -m 'CI fixture correction'
    $env:RELEASE_TAG='v0.8.11.0'; $env:GITHUB_EVENT_NAME='workflow_dispatch'
    $env:DISPATCH_SOURCE=(git rev-parse HEAD).Trim(); $env:GITHUB_ENV=Join-Path $fixtureRoot 'environment.txt'
    . $dispatchGuard
    if (!(Get-Content $env:GITHUB_ENV).Contains('RELEASE_SOURCE_SHA='+$env:DISPATCH_SOURCE)) { throw 'CI retry failed to record its actual checkout.' }
    $env:DISPATCH_SOURCE=$base
    $rejected=$false; try { . $dispatchGuard } catch { $rejected=$true }
    if (!$rejected) { throw 'Mismatched dispatch commit was accepted.' }
    'changed binary source' | Set-Content production.txt
    git add production.txt; git commit --quiet -m 'forbidden production delta'
    $env:DISPATCH_SOURCE=(git rev-parse HEAD).Trim()
    $rejected=$false; try { . $dispatchGuard } catch { $rejected=$true }
    if (!$rejected) { throw 'Production changes were accepted for an existing version.' }
    $env:RELEASE_TAG='v0.8.99.0'
    $rejected=$false; try { . $dispatchGuard } catch { $rejected=$true }
    if (!$rejected) { throw 'Missing version tag was accepted.' }
} finally {
    Pop-Location
    $env:RELEASE_TAG=$originalTag; $env:GITHUB_EVENT_NAME=$savedEvent; $env:DISPATCH_SOURCE=$savedSource; $env:GITHUB_ENV=$savedEnv
    $resolvedFixture=[IO.Path]::GetFullPath($fixtureRoot)
    $tempPrefix=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd([IO.Path]::DirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar
    if (!$resolvedFixture.StartsWith($tempPrefix,[StringComparison]::OrdinalIgnoreCase)) { throw 'Fixture cleanup escaped the temporary directory.' }
    Remove-Item -LiteralPath $resolvedFixture -Recurse -Force
}
Write-Output '4 pinned CI retry checks passed'
# Expected rejected Git commands must not leak their status to test.ps1.
$global:LASTEXITCODE = 0
