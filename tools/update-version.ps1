[CmdletBinding()]
param(
    # Whose version to raise: the toolbox (app\comp-info.version), SUSpector, youSBee or FlashStashBee.
    [ValidateSet('toolbox', 'suspector', 'yousbee', 'flashstashbee')]
    [string]$Program = 'toolbox'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

# Next release number YYYY.MM.DD.N: N grows within a day and starts from 1 on a new day.
function Get-NextVersion {
    param([string]$Current)
    if ($Current -notmatch '^(?<date>\d{4}\.\d{2}\.\d{2})\.(?<revision>\d+)$') { throw "Unexpected version: $Current" }
    $releaseDate = Get-Date -Format 'yyyy.MM.dd'
    if ([string]::CompareOrdinal($releaseDate, $Matches['date']) -lt 0) {
        throw 'The current date is earlier than the recorded release date. Check the system clock.'
    }
    $revision = if ($Matches['date'] -eq $releaseDate) { [int]$Matches['revision'] + 1 } else { 1 }
    return "$releaseDate.$revision"
}

$name = switch ($Program) { 'toolbox' { 'comp-info' } 'suspector' { 'SUSpector' } 'yousbee' { 'youSBee' } 'flashstashbee' { 'FlashStashBee' } }
$versionFile = Join-Path $root "app\$name.version"
$version = Get-NextVersion ([IO.File]::ReadAllText($versionFile).Trim())
[IO.File]::WriteAllText($versionFile, "$version`r`n", [Text.UTF8Encoding]::new($false))
Write-Output "Release version: $version"
