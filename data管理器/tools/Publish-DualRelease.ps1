[CmdletBinding()]
param(
    [string]$Version,
    [string]$NotesPath,
    [string]$Repository = 'Artkights/CCZ-DataManager',
    [switch]$SkipBuild,
    [switch]$SkipUpload,
    [switch]$AllowUpdateExisting
)
# Build + assemble + publish a DUAL-VARIANT release so the in-app updater works.
# Produces: framework-dependent exe, self-contained exe, update-manifest.json,
# SHA256.txt and license files; then creates/uploads a GitHub Release (draft -> publish).
# Future versions: just bump <Version> in DataManager.App.csproj and run
#   powershell -ExecutionPolicy Bypass -File tools/Publish-DualRelease.ps1
$ErrorActionPreference = 'Stop'
$repoRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $repoRoot 'src/DataManager.App/DataManager.App.csproj'
$projectText = Get-Content -LiteralPath $project -Raw -Encoding UTF8
if ($projectText -notmatch '<Version>([^<]+)</Version>') { throw "cannot read <Version> from $project" }
$sourceVersion = $matches[1].Trim()
if (!$Version) { $Version = $sourceVersion }
if ($Version -ne $sourceVersion) { throw "Version $Version does not match csproj $sourceVersion" }

$releaseRoot = Join-Path $repoRoot ('发布/' + $Version + '-dual')
$frameworkDir = Join-Path $releaseRoot 'framework'
$selfDir = Join-Path $releaseRoot 'self'
New-Item -ItemType Directory -Force -Path $releaseRoot, $frameworkDir, $selfDir | Out-Null

if (!$SkipBuild) {
    Write-Output 'publishing framework-dependent...'
    dotnet publish $project -c Release -p:PublishProfile=SingleFileWinX64 -p:NuGetAudit=false -p:UseSharedCompilation=false -o $frameworkDir --nologo
    if ($LASTEXITCODE -ne 0) { throw 'framework-dependent publish failed' }
    Write-Output 'publishing self-contained...'
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false -p:NuGetAudit=false -p:UseSharedCompilation=false -o $selfDir --nologo
    if ($LASTEXITCODE -ne 0) { throw 'self-contained publish failed' }
}

$fwExe = Join-Path $frameworkDir 'data管理器.exe'
$scExe = Join-Path $selfDir 'data管理器.exe'
if (!(Test-Path -LiteralPath $fwExe)) { throw "missing $fwExe" }
if (!(Test-Path -LiteralPath $scExe)) { throw "missing $scExe" }
foreach ($candidate in @($fwExe, $scExe)) {
    $productVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($candidate).ProductVersion.Split('+')[0]
    if ($productVersion -ne $Version) { throw "exe version $productVersion does not match $Version ($candidate)" }
}

$fwName = "data-manager-$Version-framework-dependent.exe"
$scName = "data-manager-$Version-self-contained.exe"
Copy-Item -LiteralPath $fwExe -Destination (Join-Path $releaseRoot $fwName) -Force
Copy-Item -LiteralPath $scExe -Destination (Join-Path $releaseRoot $scName) -Force

$licenseMap = [ordered]@{
    '第三方组件许可-Iced.txt' = 'LICENSE-Iced.txt'
    '第三方组件许可-SkiaSharp.txt' = 'LICENSE-SkiaSharp.txt'
    '第三方组件许可-OpenXML.txt' = 'LICENSE-OpenXML.txt'
    '第三方组件许可-System.IO.Packaging.txt' = 'LICENSE-System.IO.Packaging.txt'
    '第三方声明-System.IO.Packaging.txt' = 'THIRD-PARTY-NOTICES-System.IO.Packaging.txt'
}
foreach ($key in $licenseMap.Keys) {
    $src = Join-Path $frameworkDir $key
    if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination (Join-Path $releaseRoot $licenseMap[$key]) -Force }
}

& (Join-Path $PSScriptRoot 'New-UpdateManifest.ps1') -ReleaseDirectory $releaseRoot -Version $Version

$hashFiles = @($fwName, $scName, 'update-manifest.json')
$hashLines = foreach ($file in $hashFiles) {
    $hash = (Get-FileHash -LiteralPath (Join-Path $releaseRoot $file) -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash *$file"
}
$hashLines | Set-Content -LiteralPath (Join-Path $releaseRoot 'SHA256.txt') -Encoding ASCII

if (!$NotesPath) { $NotesPath = Join-Path $releaseRoot ('发布说明-' + $Version + '.md') }
if (!(Test-Path -LiteralPath $NotesPath)) { throw "notes file not found: $NotesPath" }

if ($SkipUpload) { Write-Output "assembled only: $releaseRoot"; return }

$credLines = "protocol=https`nhost=github.com`n`n" | git -c credential.interactive=never credential fill 2>$null
$cred = @{}
foreach ($line in $credLines) { if ($line -match '^([^=]+)=(.*)$') { $cred[$matches[1]] = $matches[2] } }
if (!$cred['password']) { throw 'GitHub credential not available' }
$headers = @{
    Authorization = ('Bearer ' + $cred['password'])
    Accept = 'application/vnd.github+json'
    'X-GitHub-Api-Version' = '2022-11-28'
}
$cred.Clear()
$api = "https://api.github.com/repos/$Repository"
$tag = 'v' + $Version
$main = Invoke-RestMethod -Uri ($api + '/git/ref/heads/main') -Headers $headers -TimeoutSec 60
$target = $main.object.sha

$release = $null
try { $release = Invoke-RestMethod -Uri ($api + '/releases/tags/' + $tag) -Headers $headers -TimeoutSec 60 }
catch {
    if ([int]$_.Exception.Response.StatusCode -ne 404) { throw }
    # Draft releases are not returned by /releases/tags; look them up in the list.
    $allReleases = Invoke-RestMethod -Uri ($api + '/releases?per_page=100') -Headers $headers -TimeoutSec 60
    $release = @($allReleases | Where-Object { $_.tag_name -ceq $tag } | Select-Object -First 1)
    if ($release.Count -eq 0) { $release = $null }
}

$notes = [IO.File]::ReadAllText($NotesPath, [Text.Encoding]::UTF8)
$title = 'Data 管理器 ' + $Version + ' 双版本 · 自动更新'
if (!$release) {
    $payload = @{ tag_name = $tag; target_commitish = $target; name = $title; body = $notes; draft = $true; prerelease = $false } | ConvertTo-Json -Depth 4
    $release = Invoke-RestMethod -Method Post -Uri ($api + '/releases') -Headers $headers -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($payload)) -TimeoutSec 60
    Write-Output ('created draft release: ' + $tag)
}
elseif (!$release.draft -and !$AllowUpdateExisting) { throw "release $tag is already published" }

$uploadBase = $release.upload_url -replace '\{.*$', ''
$assetNames = @(
    $fwName, $scName, 'update-manifest.json', 'SHA256.txt',
    'LICENSE-Iced.txt', 'LICENSE-SkiaSharp.txt', 'LICENSE-OpenXML.txt',
    'LICENSE-System.IO.Packaging.txt', 'THIRD-PARTY-NOTICES-System.IO.Packaging.txt')
$existing = @($release.assets)
foreach ($name in $assetNames) {
    $path = Join-Path $releaseRoot $name
    if (!(Test-Path -LiteralPath $path)) { throw "missing asset: $name" }
    $size = (Get-Item -LiteralPath $path).Length
    $digest = 'sha256:' + (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
    $hit = @($existing | Where-Object { $_.name -ceq $name })
    if ($hit.Count -eq 1 -and $hit[0].state -ceq 'uploaded' -and $hit[0].size -eq $size -and $hit[0].digest -ceq $digest) {
        Write-Output "skip existing asset: $name"
        continue
    }
    foreach ($old in $hit) {
        Invoke-RestMethod -Method Delete -Uri ($api + '/releases/assets/' + $old.id) -Headers $headers -TimeoutSec 60 | Out-Null
    }
    $uploaded = Invoke-RestMethod -Method Post -Uri ($uploadBase + '?name=' + [uri]::EscapeDataString($name) + '&label=' + [uri]::EscapeDataString($name)) -Headers $headers -ContentType 'application/octet-stream' -InFile $path -TimeoutSec 900
    if ($uploaded.name -cne $name -or $uploaded.size -ne $size) { throw "upload verification failed: $name" }
    if ($uploaded.digest -and $uploaded.digest -cne $digest) { throw "digest mismatch: $name" }
    Write-Output "uploaded: $name"
}

$publishPayload = @{ name = $title; body = $notes; draft = $false; prerelease = $false; make_latest = 'true' } | ConvertTo-Json
$published = Invoke-RestMethod -Method Patch -Uri ($api + '/releases/' + $release.id) -Headers $headers -ContentType 'application/json; charset=utf-8' -Body ([Text.Encoding]::UTF8.GetBytes($publishPayload)) -TimeoutSec 60
if ($published.tag_name -cne $tag -or $published.draft) { throw 'publish verification failed' }
$latest = Invoke-RestMethod -Uri ($api + '/releases/latest') -Headers $headers -TimeoutSec 60
if ($latest.tag_name -cne $tag) { throw "latest release is not $tag" }
Write-Output ('published: ' + $published.html_url)