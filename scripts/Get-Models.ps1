$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$cache = Join-Path $root "work"
$null = New-Item -ItemType Directory -Force -Path $cache

function Get-VerifiedAsset(
    [string]$Asset, [string]$LocalName, [string]$Hash,
    [string]$BaseUrl = "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models",
    [string]$Directory = $cache
) {
    $path = Join-Path $Directory $LocalName
    if (!(Test-Path -LiteralPath $path) -or (Get-FileHash -LiteralPath $path).Hash -ne $Hash) {
        $url = "$BaseUrl/$Asset"
        $pending = "$path.part"
        curl.exe --fail --location --show-error --retry 2 --output $pending $url
        if ($LASTEXITCODE -ne 0 -or (Get-FileHash -LiteralPath $pending).Hash -ne $Hash) {
            throw "Download or SHA-256 verification failed for $Asset"
        }
        Move-Item -LiteralPath $pending -Destination $path -Force
    }
    return $path
}

$vad = Get-VerifiedAsset "silero_vad.onnx" "silero_vad.onnx" "9E2449E1087496D8D4CABA907F23E0BD3F78D91FA552479BB9C23AC09CBB1FD6"
$models = @(
    @{ Version = "v2"; Folder = "models-en"; Archive = "english.tar.bz2"; Hash = "6FC4426B54AA549A0019B8A75B8DEA59164E71790A37AC56A045AD57F915F714" }
    @{ Version = "v3"; Folder = "models"; Archive = "parakeet.tar.bz2"; Hash = "A2BC508667E1016024D4A335627C1F3D866A0B9E70A2279FED299B18E756E3D1" }
)
foreach ($model in $models) {
    $asset = "sherpa-onnx-nemo-parakeet-tdt-0.6b-$($model.Version)-int8.tar.bz2"
    $archive = Get-VerifiedAsset $asset $model.Archive $model.Hash
    $destination = Join-Path $root $model.Folder
    $null = New-Item -ItemType Directory -Path $destination -Force
    tar.exe -xf $archive --strip-components=1 -C $destination
    if ($LASTEXITCODE -ne 0) { throw "Cannot extract $asset" }
    Copy-Item -LiteralPath $vad -Destination $destination -Force
}

$correction = Join-Path $root "correction"
$null = New-Item -ItemType Directory -Path $correction -Force
$tidy = "https://huggingface.co/struan-assembly/yapp-tidy/resolve/2e52a0d042396376e549f98dad8ffee9b78c82a6"
$manifestHash = "941AEAABE43426546A1F9B9599A4CB715C6F309A4771E9E28BB660566EF16280"
$manifestPath = Get-VerifiedAsset "manifest.json" "manifest.json" $manifestHash $tidy $correction
$manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
foreach ($file in @("tagger.onnx", "tokenizer.json", "config.json")) {
    $entry = @($manifest.files | Where-Object { $_.name -ceq $file })
    if ($entry.Count -ne 1 -or $entry[0].sha256 -notmatch '^[0-9a-f]{64}$') {
        throw "Invalid Yapp Tidy manifest entry for $file"
    }
    $null = Get-VerifiedAsset $file $file $entry[0].sha256 $tidy $correction
}
