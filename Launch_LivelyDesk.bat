@echo off
chcp 65001 >nul
set "EXE_PATH=%~dp0LivelyDesk_App\LivelyDesk.exe"
if not exist "%EXE_PATH%" set "EXE_PATH=%~dp0LivelyDesk.exe"
if not exist "%EXE_PATH%" set "EXE_PATH=%~dp0app_v122\LivelyDesk.exe"
if not exist "%EXE_PATH%" set "EXE_PATH=%~dp0bin\Release\net11.0-windows10.0.19041.0\LivelyDesk.exe"
if not exist "%EXE_PATH%" (
    echo [Loi] Khong tim thay LivelyDesk.exe!
    echo Hay GIAI NEN ^(Extract All^) toan bo file ZIP ra thu muc rieng truoc khi chay Launch_LivelyDesk.bat!
    pause
    exit /b 1
)
taskkill /F /IM LivelyDesk.exe >nul 2>&1
reg add "HKCU\Software\Microsoft\DirectX\UserGpuPreferences" /v "%EXE_PATH%" /t REG_SZ /d "GpuPreference=2;" /f >nul 2>&1
ping -n 2 127.0.0.1 >nul
start "" "%EXE_PATH%"
