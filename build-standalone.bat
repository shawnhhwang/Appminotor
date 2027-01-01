@echo off
chcp 65001 >nul
setlocal

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build-standalone.ps1" %*
set EXIT_CODE=%ERRORLEVEL%

if not defined NO_PAUSE (
    echo.
    pause
)

exit /b %EXIT_CODE%
