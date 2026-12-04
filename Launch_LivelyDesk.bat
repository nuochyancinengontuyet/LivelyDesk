@echo off
set "EXE_PATH=%~dp0LivelyDesk.exe"
if not exist "%EXE_PATH%" set "EXE_PATH=%~dp0app_media_v3\LivelyDesk.exe"
if not exist "%EXE_PATH%" set "EXE_PATH=%~dp0bin\Release\net11.0-windows10.0.19041.0\LivelyDesk.exe"
if not exist "%EXE_PATH%" set "EXE_PATH=%~dp0bin\Release\net11.0-windows\LivelyDesk.exe"
if not exist "%EXE_PATH%" (
    echo Khong tim thay LivelyDesk.exe! Hay tai ban Release hoac chay: dotnet build -c Release
    pause
    exit /b 1
)
taskkill /F /IM LivelyDesk.exe >nul 2>&1
reg add "HKCU\Software\Microsoft\DirectX\UserGpuPreferences" /v "%EXE_PATH%" /t REG_SZ /d "GpuPreference=2;" /f >nul 2>&1
timeout /t 1 /nobreak >nul
start "" "%EXE_PATH%"
