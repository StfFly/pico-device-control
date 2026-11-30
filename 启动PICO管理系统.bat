@echo off
title PICO VR Management System (PicoManager)
cd /d "%~dp0"

echo ====================================================================
echo        PICO VR Management System Launcher
echo ====================================================================
echo.

set "SERVER_DIR=%~dp0PicoVR_Server_Deploy\server"
set "SERVER_EXE=%SERVER_DIR%\PicoManager.Server.exe"

echo [1/2] Starting PICO Core Background Service...
if exist "%SERVER_EXE%" (
    pushd "%SERVER_DIR%"
    start "PICO VR Server Console [Port 8999]" "%SERVER_EXE%"
    popd
)

echo [2/2] Launching User Interface...
set "DESKTOP_EXE=%~dp0PicoVR_Desktop.exe"
if not exist "%DESKTOP_EXE%" (
    set "DESKTOP_EXE=%~dp0src-tauri\target\release\pico-manager-desktop.exe"
)
if exist "%DESKTOP_EXE%" (
    start "" "%DESKTOP_EXE%"
) else (
    timeout /t 2 /nobreak >nul
    start http://localhost:8999
)

echo.
echo ====================================================================
echo  System startup initiated!
echo  - Server Console: Running in background window (Port 8999)
echo  - Dashboard: Browser / Desktop client opened
echo  - To stop service: Run [Stop PICO VR Services.bat]
echo ====================================================================
ping 127.0.0.1 -n 3 >nul
