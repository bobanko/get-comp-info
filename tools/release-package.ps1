# Builds a program release archive: the program files plus manifest.json with their SHA-256.
# Loading this file builds nothing.

# Russian text and git output come out right in any console.
try {
    [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new()
    [Console]::InputEncoding = [System.Text.UTF8Encoding]::new()
}
catch { }

# The files of the toolbox release. The updaters and the cloud also accept scripts (*.ps1, *.bat, *.cmd) in the root
# and in console\: releases up to 2026.12.16.1 had the console version. See PROGRAM_UPDATE.md.
function Test-ProgramFileName {
    param([string]$Name)
    return $Name -ceq 'cloud-config.json' -or $Name -eq 'comp-info.exe'
}

function Get-BytesSha256 {
    param([byte[]]$Bytes)
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return ([BitConverter]::ToString($sha.ComputeHash($Bytes)) -replace '-', '').ToLowerInvariant() }
    finally { $sha.Dispose() }
}

function New-ReleasePackage {
    param(
        [Parameter(Mandatory)][string]$SourceRoot,
        [Parameter(Mandatory)][string[]]$Files,
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$Commit,
        [string[]]$Notes = @(),
        [scriptblock]$FileValidator,
        # Files that are built elsewhere: path in the archive -> file on disk (comp-info.exe -> bin\comp-info.exe).
        [hashtable]$Sources = @{},
        [Parameter(Mandatory)][string]$OutputPath
    )
    if ($null -eq $FileValidator) { $FileValidator = { param($name) Test-ProgramFileName $name } }
    Add-Type -AssemblyName System.IO.Compression
    $entries = @(foreach ($name in ($Files | Sort-Object -Unique)) {
        if (-not (& $FileValidator $name)) { throw "Файл не может входить в версию программы: $name" }
        $source = if ($Sources.ContainsKey($name)) { $Sources[$name] } else { Join-Path $SourceRoot $name }
        $bytes = [IO.File]::ReadAllBytes($source)
        [pscustomobject]@{ Path = $name; Bytes = $bytes; Sha256 = (Get-BytesSha256 $bytes) }
    })
    if ($entries.Count -eq 0) { throw 'Нет файлов для версии программы.' }

    $manifest = [ordered]@{
        version = $Version
        commit = $Commit
        publishedAt = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
        notes = @($Notes)
        files = @($entries | ForEach-Object { [ordered]@{ path = $_.Path; sha256 = $_.Sha256; size = $_.Bytes.Length } })
    }
    $manifestBytes = [Text.UTF8Encoding]::new($false).GetBytes((ConvertTo-Json -InputObject $manifest -Depth 5))

    $stream = [IO.File]::Open($OutputPath, [IO.FileMode]::CreateNew)
    try {
        $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($item in @([pscustomobject]@{ Path = 'manifest.json'; Bytes = $manifestBytes }) + $entries) {
                $entry = $archive.CreateEntry($item.Path, [IO.Compression.CompressionLevel]::Optimal)
                $output = $entry.Open()
                try { $output.Write($item.Bytes, 0, $item.Bytes.Length) } finally { $output.Dispose() }
            }
        }
        finally { $archive.Dispose() }
    }
    finally { $stream.Dispose() }

    return [pscustomobject]@{
        Path = $OutputPath
        Version = $Version
        Sha256 = (Get-FileHash -LiteralPath $OutputPath -Algorithm SHA256).Hash.ToLowerInvariant()
        Size = (Get-Item -LiteralPath $OutputPath).Length
        Files = @($entries | ForEach-Object { $_.Path })
    }
}
