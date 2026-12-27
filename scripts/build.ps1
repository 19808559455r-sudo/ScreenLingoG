<#
.SYNOPSIS
Builds ScreenLingoG and optionally runs the Core unit tests.

.DESCRIPTION
Uses the repository's bundled .tools\dotnet SDK if present; otherwise uses dotnet from PATH.
The same script works in the development workspace and in a normal .NET 10 SDK installation.
#>
[CmdletBinding()]
param(
    [switch]$Test
)

$ErrorActionPreference = "Continue"
$root = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path (Join-Path $root "ScreenLingoG.sln"))) {
    throw "Cannot find ScreenLingoG.sln next to the scripts folder."
}

Push-Location $root
try {
    $dotnet = "dotnet"
    $localDotnet = Join-Path $root ".tools\dotnet\dotnet.exe"
    if (Test-Path $localDotnet) {
        $dotnet = $localDotnet
        $dotnetRoot = Join-Path $root ".tools\dotnet"
        $env:DOTNET_ROOT = $dotnetRoot
        $env:DOTNET_MULTILEVEL_LOOKUP = "0"
        $env:DOTNET_CLI_HOME = Join-Path $root ".tools\dotnet-home"
        $env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
        $env:NUGET_PACKAGES = Join-Path $root ".tools\nuget"
        $env:TEMP = Join-Path $root ".tools\tmp"
        $env:TMP = $env:TEMP
        $env:APPDATA = Join-Path $root ".tools\appdata"
        $env:LOCALAPPDATA = Join-Path $root ".tools\appdata"
        $env:PATH = "$dotnetRoot;$env:PATH"
        New-Item -ItemType Directory -Force -Path $env:TEMP, $env:APPDATA, $env:LOCALAPPDATA | Out-Null
    }

    & $dotnet restore "ScreenLingoG.sln" --configfile "NuGet.Config" -m:1 -p:UseSharedCompilation=false -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & $dotnet build "ScreenLingoG.sln" --no-restore -m:1 -p:UseSharedCompilation=false
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    if ($Test) {
        & $dotnet test "tests\ScreenLingoG.Core.Tests\ScreenLingoG.Core.Tests.csproj" --no-restore --no-build
        exit $LASTEXITCODE
    }
}
finally {
    Pop-Location
}
