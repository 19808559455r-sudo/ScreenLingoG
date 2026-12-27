<#
.SYNOPSIS
Publishes a self-contained Windows portable build of ScreenLingoG.

.DESCRIPTION
No .NET SDK is required on the target machine. The CUDA 12 runtime and the Hy-MT3-7B Q4_K_M
model are bundled, so the end user does not need to install the CUDA Toolkit or import a model.
A missing model/VC++ redistributable is downloaded and verified by scripts\fetch-assets.ps1.
#>
[CmdletBinding()]
param(
    [string]$Runtime = "win-x64",
    [string]$Output = "artifacts\ScreenLingoG-win-x64",
    [switch]$Zip,
    [switch]$NoModels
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

    try {
        if ($NoModels) {
            & (Join-Path $PSScriptRoot "fetch-assets.ps1") -NoModels
        }
        else {
            & (Join-Path $PSScriptRoot "fetch-assets.ps1")
        }
    }
    catch {
        Write-Error "Failed to prepare bundled assets: $($_.Exception.Message)"
        exit 1
    }

    # dotnet publish does not remove files from a previous output, and a no-model build must
    # never inherit old Models\Builtin files. Start every release from a clean directory.
    if (Test-Path -LiteralPath $Output) {
        Remove-Item -LiteralPath $Output -Recurse -Force
    }

    $includeModels = if ($NoModels) { "false" } else { "true" }
    & $dotnet restore "src\ScreenLingoG.App\ScreenLingoG.App.csproj" -r $Runtime --configfile "NuGet.Config" -m:1 -p:UseSharedCompilation=false -p:NuGetAudit=false -p:IncludeBundledModels=$includeModels
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & $dotnet publish "src\ScreenLingoG.App\ScreenLingoG.App.csproj" -c Release -r $Runtime --self-contained true --no-restore -m:1 -p:UseSharedCompilation=false -p:PublishReadyToRun=false -p:DebugType=None -p:IncludeBundledModels=$includeModels -o $Output
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    if ($Zip) {
        $resolvedOutput = [System.IO.Path]::GetFullPath($Output)
        $zipParent = Split-Path -Parent $resolvedOutput
        $folderName = Split-Path -Leaf $resolvedOutput
        $zipPath = Join-Path $zipParent ($folderName + ".zip")
        if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }

        $tar = Get-Command tar.exe -ErrorAction SilentlyContinue
        if ($tar) {
            Push-Location $zipParent
            try {
                & tar.exe -a -c -f (Split-Path -Leaf $zipPath) $folderName
                if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
            }
            finally {
                Pop-Location
            }
        }
        else {
            Compress-Archive -Path (Join-Path $resolvedOutput "*") -DestinationPath $zipPath -CompressionLevel Optimal
        }

        Write-Host "ZIP: $zipPath"
    }
}
finally {
    Pop-Location
}
