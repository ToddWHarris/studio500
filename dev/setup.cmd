@echo off
rem Studio 500 setup: runs setup.ps1 with Windows PowerShell. Extra arguments are passed on (for example -Yes).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0setup.ps1" %*
set RC=%ERRORLEVEL%
if not "%RC%"=="0" pause
exit /b %RC%
