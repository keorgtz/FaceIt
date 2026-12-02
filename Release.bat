@echo off
setlocal
pushd "%~dp0"

where dotnet >nul 2>&1
if errorlevel 1 (
    echo Se necesita instalar el SDK de .NET 10 x64.
    goto :failed
)

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Get-FaceModels.ps1"
if errorlevel 1 goto :failed

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Publish-Release.ps1"
if errorlevel 1 goto :failed

start "" /D "%~dp0artifacts\Release" "%~dp0artifacts\Release\EndevourFaceIt.exe"
if errorlevel 1 goto :failed
popd
exit /b 0

:failed
echo No se pudo preparar o abrir Endevour FaceIt. Si esta abierto, cierralo e intenta de nuevo.
popd
pause
exit /b 1
