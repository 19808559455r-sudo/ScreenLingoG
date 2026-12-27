<#
.SYNOPSIS
Builds the ScreenLingoG Windows installer with Inno Setup 7.

.DESCRIPTION
Requires a completed publish folder (scripts\publish.ps1) containing the bundled model.
Uses ISCC.exe from .tools\InnoSetup, the extracted official compiler in
.tools\InnoSetup-extracted\{app}, or Inno Setup on PATH.
#>
[CmdletBinding()]
param(
    [string]$Iscc = "",
    [switch]$Zip,
    [switch]$NoModels
)

$ErrorActionPreference = "Continue"
$root = Split-Path -Parent $PSScriptRoot
$version = "0.5.4"
$variant = if ($NoModels) { "-NoModels" } else { "" }
$publishDir = Join-Path $root "artifacts\ScreenLingoG-$version$variant-win-x64"
$installerDir = Join-Path $root "artifacts\ScreenLingoG-$version$variant-Setup"
$installerName = if ($NoModels) { "ScreenLingoG-$version-NoModels-Setup.exe" } else { "ScreenLingoG-$version-Setup.exe" }
$outputPath = Join-Path $installerDir $installerName
$issPath = if ($NoModels) {
    Join-Path $root "installer\ScreenLingoG-NoModels.iss"
}
else {
    Join-Path $root "installer\ScreenLingoG.iss"
}

if (-not (Test-Path (Join-Path $publishDir "ScreenLingoG.exe"))) {
    throw "Publish folder not found: $publishDir. Run scripts\publish.ps1 first."
}
if ($NoModels) {
    $bundled = Join-Path $publishDir "Models\Builtin"
    if ((Test-Path -LiteralPath $bundled) -and (Get-ChildItem -LiteralPath $bundled -Filter *.gguf -File -ErrorAction SilentlyContinue)) {
        throw "The no-model publish folder still contains bundled models: $bundled"
    }
}
else {
    if (-not (Test-Path (Join-Path $publishDir "Models\Builtin\Hy-MT3-7B-Q4_K_M.gguf"))) {
        throw "Published app is missing the default 7B model. Run scripts\publish.ps1 -Output artifacts\ScreenLingoG-$version-win-x64 first."
    }
    if (-not (Test-Path (Join-Path $publishDir "Models\Builtin\Hy-MT3-1.8B-Q8_0.gguf"))) {
        throw "Published app is missing the optional 1.8B model. Run scripts\publish.ps1 -Output artifacts\ScreenLingoG-$version-win-x64 first."
    }
}
if (-not (Test-Path (Join-Path $publishDir "README.txt"))) {
    throw "Published app is missing README.txt. Re-run scripts\publish.ps1."
}

$isccPath = $Iscc
if (-not $isccPath) {
    $candidates = @(
        (Join-Path $root ".tools\InnoSetup\ISCC.exe"),
        (Join-Path $root ".tools\InnoSetup-extracted\{app}\ISCC.exe")
    )
    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) {
            $isccPath = $candidate
            break
        }
    }
    if (-not $isccPath) {
        $command = Get-Command iscc.exe -ErrorAction SilentlyContinue
        if ($command) { $isccPath = $command.Source }
    }
}
if (-not $isccPath -or -not (Test-Path -LiteralPath $isccPath)) {
    throw "ISCC.exe (Inno Setup 7) not found. Obtain it and put it in .tools\InnoSetup, or pass -Iscc."
}

if (Test-Path -LiteralPath $installerDir) {
    Remove-Item -LiteralPath $installerDir -Recurse -Force
}

Write-Host "Building installer with $isccPath"
& $isccPath $issPath
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}
if (-not (Test-Path -LiteralPath $outputPath)) {
    throw "ISCC completed but installer was not found: $outputPath"
}

$setupReadme = if ($NoModels) {
    Join-Path $root "installer\SETUP-README-NoModels.txt"
}
else {
    Join-Path $root "installer\SETUP-README.txt"
}
if (Test-Path -LiteralPath $setupReadme) {
    Copy-Item -LiteralPath $setupReadme -Destination $installerDir -Force
}

$parts = Get-ChildItem -LiteralPath $installerDir -File | Sort-Object Name
$totalBytes = ($parts | Measure-Object Length -Sum).Sum
Write-Host ("Installer ready: {0} ({1:N1} MB, {2} files)" -f $outputPath, ($totalBytes / 1MB), $parts.Count)
$parts | ForEach-Object { Write-Host ("  {0}  {1:N1} MB" -f $_.Name, ($_.Length / 1MB)) }

if ($Zip) {
    $zipPath = Join-Path $root "artifacts\ScreenLingoG-$version$variant-Setup-Package.zip"
    if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
    Push-Location (Join-Path $root "artifacts")
    try {
        & tar.exe -a -c -f (Split-Path -Leaf $zipPath) (Split-Path -Leaf $installerDir)
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    finally {
        Pop-Location
    }
    Write-Host "Installer package ZIP: $zipPath"
}
