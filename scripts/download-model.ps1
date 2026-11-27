$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
$targetDir = Join-Path $repoRoot 'models\multilingual-e5-small'
New-Item -ItemType Directory -Force -Path $targetDir | Out-Null

$files = @(
    @{
        Url  = 'https://huggingface.co/Xenova/multilingual-e5-small/resolve/main/onnx/model_quantized.onnx'
        Name = 'model_quantized.onnx'
    },
    @{
        Url  = 'https://huggingface.co/Xenova/multilingual-e5-small/resolve/main/tokenizer.json'
        Name = 'tokenizer.json'
    },
    @{
        Url  = 'https://huggingface.co/Xenova/multilingual-e5-small/resolve/main/sentencepiece.bpe.model'
        Name = 'sentencepiece.bpe.model'
    }
)

foreach ($f in $files) {
    $dest = Join-Path $targetDir $f.Name
    if (Test-Path $dest) {
        Write-Host "[Skip] $($f.Name) already exists."
        continue
    }
    Write-Host "[Download] $($f.Name)..."
    Invoke-WebRequest -Uri $f.Url -OutFile $dest
}

Write-Host "Done: $targetDir"
