$ErrorActionPreference = 'Stop'
$destination = Join-Path $PSScriptRoot '../src/FaceIt.Wpf/Models'
$revision = '48b10fa505aeb51fbd127fc60a5c660040e823b7'
$models = @(
    @{
        Directory = 'face_detection_yunet'
        Name = 'face_detection_yunet_2023mar.onnx'
        Sha256 = '8f2383e4dd3cfbb4553ea8718107fc0423210dc964f9f4280604804ed2552fa4'
    },
    @{
        Directory = 'face_recognition_sface'
        Name = 'face_recognition_sface_2021dec.onnx'
        Sha256 = '0ba9fbfa01b5270c96627c4ef784da859931e02f04419c829e83484087c34e79'
    }
)

function Get-ModelHash([string] $file) {
    $algorithm = [System.Security.Cryptography.SHA256]::Create()
    $stream = [System.IO.File]::OpenRead([System.IO.Path]::GetFullPath($file))
    try {
        return [BitConverter]::ToString($algorithm.ComputeHash($stream)).Replace('-', '')
    }
    finally {
        $stream.Dispose()
        $algorithm.Dispose()
    }
}

New-Item -ItemType Directory -Force -Path $destination | Out-Null
foreach ($model in $models) {
    $file = Join-Path $destination $model.Name
    if ((Test-Path -LiteralPath $file) -and ((Get-ModelHash $file) -eq $model.Sha256)) {
        continue
    }
    $temporaryFile = Join-Path $destination ("{0}.download" -f [Guid]::NewGuid())
    try {
        Write-Host "Descargando $($model.Name)..."
        $url = "https://media.githubusercontent.com/media/opencv/opencv_zoo/$revision/models/$($model.Directory)/$($model.Name)"
        & curl.exe --fail --location --silent --show-error --connect-timeout 20 --max-time 180 --retry 2 --output $temporaryFile $url
        if ($LASTEXITCODE -ne 0) {
            throw "No se pudo descargar $($model.Name)."
        }
        if ((Get-ModelHash $temporaryFile) -ne $model.Sha256) {
            throw "La suma SHA-256 de $($model.Name) no coincide."
        }
        Move-Item -LiteralPath $temporaryFile -Destination $file -Force
    }
    finally {
        if (Test-Path -LiteralPath $temporaryFile) {
            Remove-Item -LiteralPath $temporaryFile -Force
        }
    }
}
