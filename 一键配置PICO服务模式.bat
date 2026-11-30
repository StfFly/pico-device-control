@echo off
title Configure PICO Business Suite Service Mode

cd /d "%~dp0"
powershell -ExecutionPolicy Bypass -File "%~dp0scripts\Set-PicoServiceMode.ps1"
if %ERRORLEVEL% NEQ 0 (
    echo.
    echo Please make sure to run as administrator...
    pause >nul
)
