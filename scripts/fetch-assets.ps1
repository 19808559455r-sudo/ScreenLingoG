<#
.SYNOPSIS
Downloads the bundled Hy-MT3 models (7B Q4_K_M default and 1.8B Q8_0 optional) and the Microsoft Visual C++ redistributable if they are missing.

.DESCRIPTION
The models are the official Tencent Hy-MT3 7B Q4_K_M and 1.8B Q8_0 single-file GGUF builds. Each file
is verified by size and SHA-256; the Microsoft redistributable is verified by size, SHA-256 and Authenticode.
This script only prepares source/build assets; the installed app does not access the network.
#>
[CmdletBinding()]
param(
    [switch]$Force,
    [switch]$NoModels
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$curl = Get-Command curl.exe -ErrorAction SilentlyContinue
if (-not $curl) {
    throw "curl.exe was not found. Windows 10 1803+ includes it; install curl or run on a newer Windows build."
}

$modelDir = Join-Path $root "assets\models"
$redistDir = Join-Path $root "assets\redist"
New-Item -ItemType Directory -Force -Path $modelDir, $redistDir | Out-Null

$modelPath = Join-Path $modelDir "Hy-MT3-7B-Q4_K_M.gguf"
$modelStamp = $modelPath + ".sha256"
$modelSize = 5145531232
$modelSha256 = "e08a5098918c6615e1a84fbe714637237bfdc832e17761bdde4bb65878eb17c9"
$modelSources = @(
    "https://modelscope.cn/models/Tencent-Hunyuan/Hy-MT3-7B-GGUF/resolve/master/Hy-MT3-7B-Q4_K_M.gguf",
    "https://hf-mirror.com/tencent/Hy-MT3-7B-GGUF/resolve/main/Hy-MT3-7B-Q4_K_M.gguf",
    "https://huggingface.co/tencent/Hy-MT3-7B-GGUF/resolve/main/Hy-MT3-7B-Q4_K_M.gguf"
)

$redistPath = Join-Path $redistDir "vc_redist.x64.exe"
$redistSize = 25635768
$redistSha256 = "cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b"
$redistUrl = "https://download.visualstudio.microsoft.com/download/pr/ced55bd0-7b56-4221-832d-ba87f2f40e8c/CC0FF0EB1DC3F5188AE6300FAEF32BF5BEEBA4BDD6E8E445A9184072096B713B/VC_redist.x64.exe"

function Test-Sha256 {
    param([string]$Path, [string]$Expected)
    if (-not (Test-Path -LiteralPath $Path)) { return $false }
    $actual = (Get-FileHash -Algorithm SHA256 -LiteralPath $Path).Hash.ToLowerInvariant()
    return $actual -eq $Expected.ToLowerInvariant()
}

function Test-ModelPresent {
    if (-not (Test-Path -LiteralPath $modelPath)) { return $false }
    $file = Get-Item -LiteralPath $modelPath
    if ($file.Length -ne $modelSize) { return $false }
    if (Test-Path -LiteralPath $modelStamp) {
        $stamp = (Get-Content -LiteralPath $modelStamp -TotalCount 1).Trim()
        if ($stamp.StartsWith($modelSha256, [System.StringComparison]::OrdinalIgnoreCase)) { return $true }
    }
    if (-not (Test-Sha256 -Path $modelPath -Expected $modelSha256)) { return $false }
    Set-Content -LiteralPath $modelStamp -Value "$modelSha256  $([System.IO.Path]::GetFileName($modelPath))" -Encoding ASCII
    return $true
}

function Invoke-CurlDownload {
    param([string]$Url, [string]$Destination)
    $curlArgs = @("--location", "--fail", "--retry", "5", "--retry-delay", "3", "--output", $Destination)
    if ((Test-Path -LiteralPath $Destination) -and (Get-Item -LiteralPath $Destination).Length -gt 0) {
        $curlArgs += @("--continue-at", "-")
    }
    $curlArgs += $Url
    Write-Host "Downloading $Url"
    & curl.exe @curlArgs
    if ($LASTEXITCODE -ne 0) {
        throw "curl failed with exit code $LASTEXITCODE for $Url"
    }
}

function Ensure-ModelAsset {
    param(
        [string]$Label,
        [string]$Path,
        [long]$Size,
        [string]$Sha256,
        [string]$Stamp,
        [string[]]$Sources
    )
    if (-not $Force -and (Test-Path -LiteralPath $Path) -and
        ((Get-Item -LiteralPath $Path).Length -eq $Size) -and
        (Test-Path -LiteralPath $Stamp) -and
        ((Get-Content -LiteralPath $Stamp -TotalCount 1).Trim().StartsWith($Sha256, [System.StringComparison]::OrdinalIgnoreCase))) {
        Write-Host "$Label already present and verified: $Path"
        return
    }

    if (-not $Force -and (Test-Path -LiteralPath $Path) -and
        ((Get-Item -LiteralPath $Path).Length -eq $Size) -and
        (Test-Sha256 -Path $Path -Expected $Sha256)) {
        Set-Content -LiteralPath $Stamp -Value "$Sha256  $([System.IO.Path]::GetFileName($Path))" -Encoding ASCII
        Write-Host "$Label already present and verified: $Path"
        return
    }

    if (Test-Path -LiteralPath $Path) {
        if ((Get-Item -LiteralPath $Path).Length -gt $Size) {
            Remove-Item -LiteralPath $Path -Force
        }
    }

    $downloaded = $false
    $errors = New-Object System.Collections.Generic.List[string]
    foreach ($url in $Sources) {
        try {
            Invoke-CurlDownload -Url $url -Destination $Path
            if (-not (Test-Path -LiteralPath $Path) -or (Get-Item -LiteralPath $Path).Length -ne $Size) {
                throw "Downloaded model size does not match $Size bytes."
            }
            if (-not (Test-Sha256 -Path $Path -Expected $Sha256)) {
                throw "Downloaded model SHA-256 does not match the expected value."
            }
            $downloaded = $true
            break
        }
        catch {
            $errors.Add("$url : $($_.Exception.Message)")
            Write-Warning "Source failed: $url"
            if (Test-Path -LiteralPath $Path) {
                if ((Get-Item -LiteralPath $Path).Length -ge $Size) {
                    Remove-Item -LiteralPath $Path -Force
                }
            }
        }
    }

    if (-not $downloaded) {
        throw ("$Label download failed from all sources:`n" + ($errors -join "`n"))
    }

    Set-Content -LiteralPath $Stamp -Value "$Sha256  $([System.IO.Path]::GetFileName($Path))" -Encoding ASCII
    Write-Host "$Label ready: $Path"
}

if (-not $NoModels) {
if (-not $Force -and (Test-ModelPresent)) {
    Write-Host "Model already present and verified: $modelPath"
}
else {
    if (Test-Path -LiteralPath $modelPath) {
        $existing = (Get-Item -LiteralPath $modelPath).Length
        if ($existing -gt $modelSize) {
            Write-Host "Existing model is larger than expected; removing it."
            Remove-Item -LiteralPath $modelPath -Force
        }
    }

    $downloaded = $false
    $errors = New-Object System.Collections.Generic.List[string]
    foreach ($url in $modelSources) {
        try {
            Invoke-CurlDownload -Url $url -Destination $modelPath
            if (-not (Test-Path -LiteralPath $modelPath) -or (Get-Item -LiteralPath $modelPath).Length -ne $modelSize) {
                throw "Downloaded model size does not match $modelSize bytes."
            }
            if (-not (Test-Sha256 -Path $modelPath -Expected $modelSha256)) {
                throw "Downloaded model SHA-256 does not match the expected value."
            }

            $downloaded = $true
            break
        }
        catch {
            $errors.Add("$url : $($_.Exception.Message)")
            Write-Warning "Source failed: $url"
            if (Test-Path -LiteralPath $modelPath) {
                # A bad/complete-different file cannot be resumed; a partial file may be resumed from
                # the next source because all sources serve the same official GGUF bytes.
                if ((Get-Item -LiteralPath $modelPath).Length -ge $modelSize) {
                    Remove-Item -LiteralPath $modelPath -Force
                }
            }
        }
    }

    if (-not $downloaded) {
        throw ("Model download failed from all sources:`n" + ($errors -join "`n"))
    }

    Set-Content -LiteralPath $modelStamp -Value "$modelSha256  $([System.IO.Path]::GetFileName($modelPath))" -Encoding ASCII
    Write-Host "Model ready: $modelPath"
}

$optionalModelPath = Join-Path $modelDir "Hy-MT3-1.8B-Q8_0.gguf"
$optionalModelStamp = $optionalModelPath + ".sha256"
$optionalModelSize = 1908528448
$optionalModelSha256 = "03e246991a57d31fe01ac203331e032eabd327ffd0098e570411b811f6119af8"
$optionalModelSources = @(
    "https://modelscope.cn/models/Tencent-Hunyuan/Hy-MT3-1.8B-GGUF/resolve/master/Hy-MT3-1.8B-Q8_0.gguf",
    "https://hf-mirror.com/tencent/Hy-MT3-1.8B-GGUF/resolve/main/Hy-MT3-1.8B-Q8_0.gguf",
    "https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF/resolve/main/Hy-MT3-1.8B-Q8_0.gguf"
)
Ensure-ModelAsset -Label "Hy-MT3-1.8B Q8_0" -Path $optionalModelPath -Size $optionalModelSize `
    -Sha256 $optionalModelSha256 -Stamp $optionalModelStamp -Sources $optionalModelSources
}
else {
    Write-Host "NoModels: skipping bundled translation model downloads."
}

if (-not $Force -and (Test-Path -LiteralPath $redistPath) -and
    ((Get-Item -LiteralPath $redistPath).Length -eq $redistSize) -and
    (Test-Sha256 -Path $redistPath -Expected $redistSha256) -and
    ((Get-AuthenticodeSignature -LiteralPath $redistPath).Status -eq "Valid")) {
    Write-Host "VC++ redistributable already present and verified: $redistPath"
}
else {
    if (Test-Path -LiteralPath $redistPath) { Remove-Item -LiteralPath $redistPath -Force }
    Invoke-CurlDownload -Url $redistUrl -Destination $redistPath
    if ((Get-Item -LiteralPath $redistPath).Length -ne $redistSize -or
        -not (Test-Sha256 -Path $redistPath -Expected $redistSha256)) {
        throw "VC++ redistributable size or SHA-256 mismatch."
    }
    $signature = Get-AuthenticodeSignature -LiteralPath $redistPath
    if ($signature.Status -ne "Valid" -or $signature.SignerCertificate.Subject -notmatch "Microsoft") {
        throw "VC++ redistributable Authenticode signature is not valid."
    }
    Write-Host "VC++ redistributable ready: $redistPath"
}

# CUDA 12 runtime DLLs (cudart, cuBLAS, cuBLASLt) are copied next to the app for the
# LLamaSharp CUDA backend. They are not stored in git (the largest is ~474 MB); download the
# official NVIDIA CUDA 12.4 redistributable archives and extract only the required DLLs.
$cudaDir = Join-Path $root "src\ScreenLingoG.App\Runtime\cuda12"
$cudaCacheDir = Join-Path $root "assets\cuda"
$cudaDlls = @(
    @{ Name = "cudart64_12.dll";   Size = 553984;   Sha256 = "d28e42265da7462162a54da6b7a99ea4fa2caf8139d862bb500db875d0b32dfc" },
    @{ Name = "cublas64_12.dll";   Size = 100033536; Sha256 = "e40202fe4223c1cd2d2dce7beec59e1ed61c7801bd827309183be9b50e358f4c" },
    @{ Name = "cublasLt64_12.dll"; Size = 473551360; Sha256 = "2a896460bef60ed57ef32b0875812f355a6984e671d638bb632f5e8c1d7a831f" }
)
$cudaArchives = @(
    @{
        Name = "cuda_cudart-windows-x86_64-12.4.127-archive.zip"
        Url = "https://developer.download.nvidia.com/compute/cuda/redist/cuda_cudart/windows-x86_64/cuda_cudart-windows-x86_64-12.4.127-archive.zip"
        Size = 2474721
        Sha256 = "6a1c32e68ee1a95ca17334691ff9ad1ffe7f352c24a083d55e4c96b8063b2bcb"
        Dlls = @("cudart64_12.dll")
    },
    @{
        Name = "libcublas-windows-x86_64-12.4.5.8-archive.zip"
        Url = "https://developer.download.nvidia.com/compute/cuda/redist/libcublas/windows-x86_64/libcublas-windows-x86_64-12.4.5.8-archive.zip"
        Size = 391538487
        Sha256 = "698140f12da055a3709eee2e022fcfe7bc8edf31f30115e3f7a5c877a9491de5"
        Dlls = @("cublas64_12.dll", "cublasLt64_12.dll")
    }
)

$cudaComplete = $true
foreach ($dll in $cudaDlls) {
    $path = Join-Path $cudaDir $dll.Name
    if (-not (Test-Path -LiteralPath $path) -or
        (Get-Item -LiteralPath $path).Length -ne $dll.Size -or
        -not (Test-Sha256 -Path $path -Expected $dll.Sha256)) {
        $cudaComplete = $false
        break
    }
}

if ($cudaComplete) {
    Write-Host "CUDA runtime already present and verified: $cudaDir"
}
else {
    New-Item -ItemType Directory -Force -Path $cudaDir, $cudaCacheDir | Out-Null
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    foreach ($archive in $cudaArchives) {
        $zipPath = Join-Path $cudaCacheDir $archive.Name
        if (Test-Path -LiteralPath $zipPath) {
            $existingLength = (Get-Item -LiteralPath $zipPath).Length
            if ($existingLength -gt $archive.Size -or
                ($existingLength -eq $archive.Size -and -not (Test-Sha256 -Path $zipPath -Expected $archive.Sha256))) {
                Remove-Item -LiteralPath $zipPath -Force
            }
        }

        if (-not (Test-Path -LiteralPath $zipPath) -or
            (Get-Item -LiteralPath $zipPath).Length -ne $archive.Size -or
            -not (Test-Sha256 -Path $zipPath -Expected $archive.Sha256)) {
            Invoke-CurlDownload -Url $archive.Url -Destination $zipPath
        }
        if ((Get-Item -LiteralPath $zipPath).Length -ne $archive.Size -or
            -not (Test-Sha256 -Path $zipPath -Expected $archive.Sha256)) {
            throw "CUDA archive size or SHA-256 mismatch: $zipPath"
        }

        $zip = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
        try {
            foreach ($entry in $zip.Entries) {
                if ($archive.Dlls -contains $entry.Name) {
                    [System.IO.Compression.ZipFileExtensions]::ExtractToFile(
                        $entry, (Join-Path $cudaDir $entry.Name), $true)
                }
            }
        }
        finally {
            $zip.Dispose()
        }
    }

    foreach ($dll in $cudaDlls) {
        $path = Join-Path $cudaDir $dll.Name
        if (-not (Test-Path -LiteralPath $path) -or
            (Get-Item -LiteralPath $path).Length -ne $dll.Size -or
            -not (Test-Sha256 -Path $path -Expected $dll.Sha256)) {
            throw "CUDA runtime DLL is missing or has the wrong SHA-256: $path"
        }
    }
    Write-Host "CUDA runtime ready: $cudaDir"
}

Write-Host "All bundled assets are present."
