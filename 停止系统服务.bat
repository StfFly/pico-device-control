@echo off
title Stop PICO VR Services
cd /d "%~dp0"

echo ====================================================================
echo        Stopping all PICO VR Services and Processes...
echo ====================================================================
echo.

taskkill /F /IM "PicoManager.Server.exe" >nul 2>&1
taskkill /F /IM "livekit-server.exe" >nul 2>&1
if %ERRORLEVEL% equ 0 (
    echo [OK] Background service (PicoManager.Server.exe / livekit-server.exe) has been stopped.
) else (
    echo [INFO] Background service was not running.
)

taskkill /F /IM "pico-manager-desktop.exe" >nul 2>&1
taskkill /F /IM "PicoVR_Desktop.exe" >nul 2>&1

echo.
echo ====================================================================
echo  All PICO services stopped. Ports 8999 and 8998 are now released.
echo  You can now update, delete, or replace files safely.
echo ====================================================================
echo.
pause
