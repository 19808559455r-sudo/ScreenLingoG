<#
.SYNOPSIS
Splits a large release file into GitHub-release-friendly parts (< 2 GiB each).

.DESCRIPTION
GitHub allows at most 2 GiB per release asset. The ScreenLingoG maintainer release flow splits
the with-models portable ZIP into .part001, .part002, ... files; users join them with
Join-ReleaseParts.ps1. The default part size is 1,950,000,000 bytes (about 1.82 GiB).

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\Split-ReleaseParts.ps1 `
  -InputFile artifacts\ScreenLingoG-0.5.4-win-x64.zip -OutputDirectory artifacts\release-parts
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$InputFile,
    [string]$OutputDirectory = ".",
    [long]$PartSizeBytes = 1950000000
)

$ErrorActionPreference = "Stop"
if ($PartSizeBytes -le 0 -or $PartSizeBytes -ge 2GB) {
    throw "PartSizeBytes must be greater than 0 and smaller than 2 GiB (2147483648 bytes)."
}

$inputPath = (Resolve-Path -LiteralPath $InputFile).Path
$outputDir = [System.IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $outputDir | Out-Null
$baseName = [System.IO.Path]::GetFileName($inputPath)

Get-ChildItem -LiteralPath $outputDir -File -Filter ($baseName + ".part*") -ErrorAction SilentlyContinue |
    Remove-Item -Force

$inputStream = [System.IO.File]::OpenRead($inputPath)
try {
    $bufferSize = 4MB
    $buffer = New-Object byte[] $bufferSize
    $partNumber = 0
    while ($inputStream.Position -lt $inputStream.Length) {
        $partNumber++
        $partPath = Join-Path $outputDir ("{0}.part{1:000}" -f $baseName, $partNumber)
        $remaining = $inputStream.Length - $inputStream.Position
        $toWrite = [Math]::Min($PartSizeBytes, $remaining)
        $partStream = [System.IO.File]::Open($partPath, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        try {
            $written = 0L
            while ($written -lt $toWrite) {
                $want = [int][Math]::Min([long]$buffer.Length, $toWrite - $written)
                $read = $inputStream.Read($buffer, 0, $want)
                if ($read -le 0) { throw "Unexpected end of input file." }
                $partStream.Write($buffer, 0, $read)
                $written += $read
            }
        }
        finally {
            $partStream.Dispose()
        }
        Write-Host ("Wrote {0} ({1:N0} bytes)" -f $partPath, $toWrite)
    }
}
finally {
    $inputStream.Dispose()
}

Write-Host ("Split complete: {0} part(s) in {1}" -f $partNumber, $outputDir)
