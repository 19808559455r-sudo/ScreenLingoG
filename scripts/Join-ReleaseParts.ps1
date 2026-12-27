<#
.SYNOPSIS
Joins the split release archive parts of ScreenLingoG into one ZIP file.

.DESCRIPTION
GitHub releases allow at most 2 GiB per uploaded file, so the with-models portable ZIP is
published as .part001, .part002, ... files. Download every part into one folder and run this
script to rebuild the original ZIP. The script also prints and optionally verifies its SHA-256.

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File .\Join-ReleaseParts.ps1 `
  -InputDirectory . -BaseName ScreenLingoG-0.5.4-win-x64.zip `
  -OutputFile .\ScreenLingoG-0.5.4-win-x64.zip
#>
[CmdletBinding()]
param(
    [string]$InputDirectory = ".",
    [Parameter(Mandatory = $true)]
    [string]$BaseName,
    [string]$OutputFile = "",
    [string]$ExpectedSha256 = "",
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$inputDir = (Resolve-Path -LiteralPath $InputDirectory).Path
$parts = @(Get-ChildItem -LiteralPath $inputDir -File -Filter ($BaseName + ".part*") | Sort-Object Name)
if ($parts.Count -eq 0) {
    throw "No parts found for '$BaseName' in '$inputDir'. Download all $BaseName.part* files first."
}

for ($i = 0; $i -lt $parts.Count; $i++) {
    $expectedSuffix = ".part{0:000}" -f ($i + 1)
    if (-not $parts[$i].Name.EndsWith($expectedSuffix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw ("Part sequence is incomplete or uneven. Expected {0}{1}, found {2}." -f $BaseName, $expectedSuffix, $parts[$i].Name)
    }
}

if ([string]::IsNullOrWhiteSpace($OutputFile)) {
    $OutputFile = Join-Path $inputDir $BaseName
}
$outputPath = [System.IO.Path]::GetFullPath($OutputFile)
if (Test-Path -LiteralPath $outputPath) {
    if (-not $Force) {
        throw "Output already exists: $outputPath. Use -Force to overwrite, or choose another -OutputFile."
    }
    Remove-Item -LiteralPath $outputPath -Force
}
if (-not (Test-Path -LiteralPath (Split-Path -Parent $outputPath))) {
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $outputPath) | Out-Null
}

$bufferSize = 4MB
$buffer = New-Object byte[] $bufferSize
$output = [System.IO.File]::Open($outputPath, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
try {
    foreach ($part in $parts) {
        $input = [System.IO.File]::OpenRead($part.FullName)
        try {
            while (($read = $input.Read($buffer, 0, $buffer.Length)) -gt 0) {
                $output.Write($buffer, 0, $read)
            }
        }
        finally {
            $input.Dispose()
        }
        Write-Host ("Joined {0} ({1:N0} bytes)" -f $part.Name, $part.Length)
    }
}
finally {
    $output.Dispose()
}

$joined = Get-Item -LiteralPath $outputPath
$hash = (Get-FileHash -LiteralPath $outputPath -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Host ("Joined: {0} ({1:N0} bytes)" -f $joined.FullName, $joined.Length)
Write-Host ("SHA-256: {0}" -f $hash)

if (-not [string]::IsNullOrWhiteSpace($ExpectedSha256)) {
    $expected = $ExpectedSha256.Trim().ToLowerInvariant()
    if ($hash -ne $expected) {
        Write-Error ("SHA-256 mismatch! Expected {0}, got {1}. Delete the joined file and download the parts again." -f $expected, $hash)
        exit 1
    }
    Write-Host "SHA-256 matches the expected value."
}
