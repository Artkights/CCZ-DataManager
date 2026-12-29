[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$ReleaseDirectory,
    [Parameter(Mandatory)][string]$Version,
    [string]$OutputPath
)
# Generates a stable update-manifest.json that the client prefers.
# Keeps asset-naming drift out of the client: the client picks assets by
# version / file / sha256 declared here instead of relying on exact filenames.
# Usage:
#   powershell -ExecutionPolicy Bypass -File ./New-UpdateManifest.ps1 `
#       -ReleaseDirectory ../发布/1.2026.1216.1 -Version 1.2026.1216.1
$ErrorActionPreference = 'Stop'
$ReleaseDirectory = [IO.Path]::GetFullPath($ReleaseDirectory)
if (!(Test-Path -LiteralPath $ReleaseDirectory -PathType Container)) { throw "Release directory not found: $ReleaseDirectory" }
if (!$OutputPath) { $OutputPath = Join-Path $ReleaseDirectory 'update-manifest.json' }
$OutputPath = [IO.Path]::GetFullPath($OutputPath)

# 40 MiB: a framework-dependent single-file exe is ~16 MB, a self-contained one ~76 MB.
$SelfContainedThresholdBytes = 40L * 1024 * 1024

function Get-Channel([string]$Name, [long]$Size) {
    # Filename is authoritative: ReadyToRun framework-dependent builds can exceed
    # the size threshold, so only fall back to size for unrecognized names.
    if ($Name -match 'self[-_]?contained') { return 'self' }
    if ($Name -match 'framework[-_]?dependent' -or $Name -match 'framework') { return 'framework' }
    if ($Size -ge $SelfContainedThresholdBytes) { return 'self' }
    return 'framework'
}

$assets = @()
$exeFiles = @(Get-ChildItem -LiteralPath $ReleaseDirectory -File -Filter *.exe |
    Where-Object { $_.Name -notmatch 'license|notice' } |
    Sort-Object @{ Expression = { if ((Get-Channel $_.Name $_.Length) -eq 'framework') { 0 } else { 1 } } }, Name)
foreach ($exe in $exeFiles) {
    $assets += [ordered]@{
        channel = Get-Channel $exe.Name $exe.Length
        file    = $exe.Name
        size    = $exe.Length
        sha256  = (Get-FileHash -LiteralPath $exe.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}
if ($assets.Count -eq 0) { throw "No publishable .exe in release directory: $ReleaseDirectory" }

$manifest = [ordered]@{
    schema      = 'ccz.data-manager.update-manifest.v1'
    version     = $Version
    publishedAt = [DateTimeOffset]::Now.ToString('O')
    repository  = 'Artkights/CCZ-DataManager'
    assets      = $assets
}
$manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $OutputPath -Encoding UTF8
Write-Output ("update-manifest generated: " + $OutputPath)
