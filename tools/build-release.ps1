# Builds dist\comp-info-<version>.zip from bin\comp-info.exe.
# Used by .github/workflows/release.yml; can be run locally to check a release.
[CmdletBinding()]
param(
    # Expected version, e.g. from the Git tag. Must match app\comp-info.version.
    [string]$Version,
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'release-package.ps1')

function Invoke-Git {
    param([string[]]$Arguments, [switch]$AllowFailure)
    $previous = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $output = & git -C $root @Arguments 2>$null } finally { $ErrorActionPreference = $previous }
    if ($LASTEXITCODE -ne 0) {
        if ($AllowFailure) { return $null }
        throw "git $($Arguments -join ' ') завершился с кодом $LASTEXITCODE"
    }
    return $output
}

$codeVersion = ([IO.File]::ReadAllText((Join-Path $root 'app\comp-info.version'))).Trim()
if (-not $Version) { $Version = $codeVersion }
if ($Version -ne $codeVersion) {
    throw "Версия $Version не совпадает с версией в app\comp-info.version ($codeVersion). Запустите tools/update-version.BAT и закоммитьте изменение."
}

# The program is built by tools\build.BAT, not stored in Git. Updaters older than 2026.11.06.1 refuse an archive
# with it; the cloud gives them the newest release without it first. See PROGRAM_UPDATE.md.
$exe = Join-Path $root 'bin\comp-info.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw 'Нет bin\comp-info.exe: сначала выполните tools\build.BAT.' }
$built = (Get-Item -LiteralPath $exe).VersionInfo.FileVersion
if ($built -ne $Version) { throw "comp-info.exe собран для версии $built, а выпускается $Version. Выполните tools\build.BAT." }
$files = @('comp-info.exe')
$commit = ([string](Invoke-Git @('rev-parse', 'HEAD'))).Trim()

# "Что нового": commit subjects since the previous version tag (or the last 20 commits).
# Tags whose publishing was cancelled: nobody got these versions, their changes belong to the next one.
$unpublished = @('v2026.12.30.1')
$excluded = @("v$Version") + $unpublished | ForEach-Object { '--exclude'; $_ }
$previousTag = Invoke-Git (@('describe', '--tags', '--abbrev=0', '--match', 'v*') + $excluded + @('HEAD')) -AllowFailure
$range = if ($previousTag) { @("$(([string]$previousTag).Trim())..HEAD") } else { @('-n', '20', 'HEAD') }
$notes = @(Invoke-Git (@('log', '--pretty=format:%s') + $range) | Where-Object { $_ -and $_ -notmatch '^chore: version' })

if (-not $OutputDirectory) { $OutputDirectory = Join-Path $root 'dist' }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$output = Join-Path $OutputDirectory "comp-info-$Version.zip"
if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output }

$package = New-ReleasePackage -SourceRoot $root -Files $files -Sources @{ 'comp-info.exe' = $exe } -Version $Version -Commit $commit -Notes $notes -OutputPath $output
Write-Host "Версия ${Version}: $($package.Files.Count) файлов, $($package.Size) байт" -ForegroundColor Green
Write-Host $package.Path -ForegroundColor Cyan
Write-Output $package
