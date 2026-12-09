# Plan 12.5, 12c: downloads the eKYC face models into .runtime/models (ignored by git). Safe to re-run: files whose
# SHA-256 already matches are kept. About 290 MB to download, 200 MB kept.
#  - InsightFace buffalo_l (official release v0.7): det_10g (SCRFD), w600k_r50 (ArcFace), 2d106det. Non-commercial
#    research use only, which fits this local demo.
#  - MiniFASNet V2 and V1SE (Silent-Face-Anti-Spoofing, Apache-2.0), ONNX export from yakhyo/face-anti-spoofing.
# The hashes match the independent registry of yakhyo/uniface (checked 09/12/2026).
param([string]$Target = (Join-Path (Split-Path -Parent $PSScriptRoot) '.runtime\models'))
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$buffalo = 'https://github.com/deepinsight/insightface/releases/download/v0.7/buffalo_l.zip'
$models = [ordered]@{
    'det_10g.onnx'        = @{ Sha = '5838f7fe053675b1c7a08b633df49e7af5495cee0493c7dcf6697200b85b5b91'; Zip = $true }
    'w600k_r50.onnx'      = @{ Sha = '4c06341c33c2ca1f86781dab0e829f88ad5b64be9fba56e56bc9ebdefc619e43'; Zip = $true }
    '2d106det.onnx'       = @{ Sha = 'f001b856447c413801ef5c42091ed0cd516fcd21f2d6b79635b1e733a7109dbf'; Zip = $true }
    'MiniFASNetV2.onnx'   = @{ Sha = 'b32929adc2d9c34b9486f8c4c7bc97c1b69bc0ea9befefc380e4faae4e463907'; Url = 'https://github.com/yakhyo/face-anti-spoofing/releases/download/weights/MiniFASNetV2.onnx' }
    'MiniFASNetV1SE.onnx' = @{ Sha = 'ebab7f90c7833fbccd46d3a555410e78d969db5438e169b6524be444862b3676'; Url = 'https://github.com/yakhyo/face-anti-spoofing/releases/download/weights/MiniFASNetV1SE.onnx' }
}

function Test-Model([string]$Path, [string]$Sha) {
    (Test-Path -LiteralPath $Path) -and (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash -eq $Sha.ToUpperInvariant()
}

New-Item -ItemType Directory -Force -Path $Target | Out-Null
$missing = @($models.Keys | Where-Object { -not (Test-Model (Join-Path $Target $_) $models[$_].Sha) })
if ($missing.Count -eq 0) { Write-Host "Face models already present in $Target"; return }

if ($missing | Where-Object { $models[$_].Zip }) {
    $zip = Join-Path $Target 'buffalo_l.zip.part'
    Write-Host 'Downloading InsightFace buffalo_l (about 290 MB)...'
    Invoke-WebRequest -Uri $buffalo -OutFile $zip -UseBasicParsing
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        foreach ($name in $missing | Where-Object { $models[$_].Zip }) {
            $entry = $archive.Entries | Where-Object { $_.Name -eq $name } | Select-Object -First 1
            if (-not $entry) { throw "$name is missing from buffalo_l.zip." }
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry, (Join-Path $Target "$name.part"), $true)
        }
    } finally { $archive.Dispose(); Remove-Item -LiteralPath $zip -Force }
}
foreach ($name in $missing | Where-Object { -not $models[$_].Zip }) {
    Write-Host "Downloading $name..."
    Invoke-WebRequest -Uri $models[$name].Url -OutFile (Join-Path $Target "$name.part") -UseBasicParsing
}
foreach ($name in $missing) {
    $part = Join-Path $Target "$name.part"
    if (-not (Test-Model $part $models[$name].Sha)) { Remove-Item -LiteralPath $part -Force; throw "$name does not match the expected SHA-256." }
    Move-Item -LiteralPath $part -Destination (Join-Path $Target $name) -Force
}
Write-Host "Face models ready in $Target"
