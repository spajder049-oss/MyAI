# Downloads stable-diffusion.cpp (sd-cli.exe) and a small image model into the "sd" folder.
# Installs a GPU (Vulkan) build, plus a CPU build into sd\cpu as a fallback.
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$dir = Join-Path $PSScriptRoot 'sd'
New-Item -ItemType Directory -Force -Path $dir | Out-Null

Write-Host 'Looking for the latest stable-diffusion.cpp release...'
$rel = Invoke-RestMethod 'https://api.github.com/repos/leejet/stable-diffusion.cpp/releases/latest' -Headers @{ 'User-Agent' = 'MyAI' }

function Install-Sd($pattern, $dest) {
    if (Test-Path (Join-Path $dest 'sd-cli.exe')) { Write-Host "Already present: $dest"; return $true }
    $asset = $rel.assets | Where-Object { $_.name -match $pattern } | Select-Object -First 1
    if (-not $asset) { return $false }
    Write-Host ('Downloading ' + $asset.name + ' ...')
    New-Item -ItemType Directory -Force -Path $dest | Out-Null
    $zip = Join-Path $env:TEMP ('sd_' + [guid]::NewGuid().ToString('N') + '.zip')
    Invoke-WebRequest $asset.browser_download_url -OutFile $zip
    Expand-Archive $zip -DestinationPath $dest -Force
    $f = Get-ChildItem $dest -Recurse -Filter 'sd-cli.exe' | Select-Object -First 1
    if (-not $f) { return $false }
    if ($f.DirectoryName -ne $dest) { Copy-Item (Join-Path $f.DirectoryName '*') $dest -Recurse -Force }
    return $true
}

$gpu = Install-Sd 'win.*vulkan.*x64.*\.zip$' $dir
$cpu = Install-Sd 'win.*avx2.*x64.*\.zip$' (Join-Path $dir 'cpu')
if (-not $gpu -and -not $cpu) {
    throw 'No Windows build found. Download it manually: https://github.com/leejet/stable-diffusion.cpp/releases'
}
if ($gpu) { Write-Host 'GPU (Vulkan) build is ready.' }
if ($cpu) { Write-Host 'CPU fallback build is ready.' }

$has = Get-ChildItem -Path $dir -File | Where-Object { $_.Extension -in '.safetensors', '.gguf', '.ckpt' }
if (-not $has) {
    Write-Host 'Downloading the image model (several GB, please wait, the progress is shown below)...'
    $url = 'https://huggingface.co/stabilityai/sd-turbo/resolve/main/sd_turbo.safetensors'
    & curl.exe -L --fail -o (Join-Path $dir 'sd_turbo.safetensors') $url
    if ($LASTEXITCODE -ne 0) {
        Remove-Item (Join-Path $dir 'sd_turbo.safetensors') -ErrorAction SilentlyContinue
        Write-Host ''
        Write-Host 'Could not download the model automatically.'
        Write-Host 'Download any SD-Turbo / SD 1.5 .safetensors file manually from huggingface.co and put it into the sd folder.'
    } else {
        Write-Host 'Model is ready.'
    }
} else {
    Write-Host 'Model already present.'
}
Write-Host ''
Write-Host 'Done. Now start Akvin and write: narisuy kota v kosmose (in Russian letters)'
