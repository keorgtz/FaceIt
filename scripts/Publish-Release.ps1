$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$artifacts = Join-Path $root 'artifacts'
$release = Join-Path $artifacts 'Release'
$staging = Join-Path $artifacts ('.publish-' + [Guid]::NewGuid().ToString('N'))
$executable = 'EndevourFaceIt.exe'
$destination = Join-Path $release $executable

foreach ($folder in @($artifacts, $release)) {
    if (Test-Path -LiteralPath $folder) {
        $item = Get-Item -LiteralPath $folder -Force
        if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "La ruta de salida debe ser una carpeta local: $folder"
        }
    }
}

function Find-VisualCppRuntime {
    $roots = @()
    if ($env:VCToolsRedistDir) {
        $roots += $env:VCToolsRedistDir
    }
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
    if (Test-Path -LiteralPath $vswhere) {
        $installations = & $vswhere -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
        foreach ($installation in $installations) {
            $redist = Join-Path $installation 'VC\Redist\MSVC'
            if (Test-Path -LiteralPath $redist) {
                $roots += Get-ChildItem -LiteralPath $redist -Directory |
                    Where-Object Name -Match '^\d+\.\d+\.\d+$' |
                    Sort-Object { [version]$_.Name } -Descending |
                    Select-Object -ExpandProperty FullName
            }
        }
    }

    $required = @('msvcp140.dll', 'msvcp140_1.dll', 'vcruntime140.dll', 'vcruntime140_1.dll')
    foreach ($candidate in $roots) {
        $platform = Join-Path $candidate 'x64'
        if (-not (Test-Path -LiteralPath $platform)) { continue }
        foreach ($crt in Get-ChildItem -LiteralPath $platform -Directory -Filter 'Microsoft.VC*.CRT') {
            $missing = $required | Where-Object { -not (Test-Path -LiteralPath (Join-Path $crt.FullName $_) -PathType Leaf) }
            if (-not $missing) { return $crt.FullName }
        }
    }
}

$publishArguments = @('publish', (Join-Path $root 'src\FaceIt.Wpf\FaceIt.Wpf.csproj'),
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-p:PublishProfile=Portable', '-o', $staging)
$crtDirectory = Find-VisualCppRuntime
if ($crtDirectory) {
    $publishArguments += "-p:FaceItCrtDirectory=$crtDirectory"
}
else {
    Write-Warning 'El reconocimiento facial usara el runtime Visual C++ v14 instalado en la estacion.'
}

$backup = $null
try {
    & dotnet @publishArguments
    if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar el Release.' }

    $files = @(Get-ChildItem -LiteralPath $staging -Force)
    if ($files.Count -ne 1 -or $files[0].PSIsContainer -or $files[0].Name -ne 'FaceIt.exe') {
        throw 'La publicacion no produjo un unico FaceIt.exe.'
    }
    Rename-Item -LiteralPath $files[0].FullName -NewName $executable
    $published = Join-Path $staging $executable

    if (Test-Path -LiteralPath $release) {
        $previous = @(Get-ChildItem -LiteralPath $release -Force)
        if ($previous.Count -eq 1 -and $previous[0].Name -eq $executable -and -not $previous[0].PSIsContainer) {
            [IO.File]::Replace($published, $destination, [NullString]::Value)
        }
        else {
            $backup = Join-Path $artifacts ('Release-anterior-' + [Guid]::NewGuid().ToString('N'))
            Move-Item -LiteralPath $release -Destination $backup
            Move-Item -LiteralPath $staging -Destination $release
            Write-Host "Publicacion anterior conservada en $backup"
        }
    }
    else {
        Move-Item -LiteralPath $staging -Destination $release
    }

    $size = (Get-Item -LiteralPath $destination).Length / 1MB
    Write-Host ('Publicado: {0} ({1:N1} MiB)' -f $destination, $size)
}
catch {
    if ($backup -and (Test-Path -LiteralPath $backup) -and -not (Test-Path -LiteralPath $release)) {
        Move-Item -LiteralPath $backup -Destination $release
    }
    throw
}
finally {
    if ((Test-Path -LiteralPath $staging) -and -not (Get-ChildItem -LiteralPath $staging -Force | Select-Object -First 1)) {
        Remove-Item -LiteralPath $staging
    }
}
