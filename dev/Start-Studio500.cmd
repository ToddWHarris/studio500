@echo off
rem Start Studio 500 (the Launcher). Extra arguments go to Start-Studio500.ps1, for example: Start-Studio500.cmd -App Logic (or -App View)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Start-Studio500.ps1" %*
set RC=%ERRORLEVEL%
if not "%RC%"=="0" pause
exit /b %RC%
