@echo off
rem Studio 500 View on Windows: version, sample project check and one read from the local emulator. No GUI.
rem Set STUDIO500_VIEW_ENDPOINT to another 127.0.0.1 port if the emulator is not on 44838.
setlocal
cd /d "%~dp0"
set "PROJ=projects\Sample-Station.hmi.json"
if "%STUDIO500_VIEW_ENDPOINT%"=="" set "STUDIO500_VIEW_ENDPOINT=127.0.0.1:44838"
"%~dp0Studio500.View.exe" --version
"%~dp0Studio500.View.exe" --project "%PROJ%" --validate
"%~dp0Studio500.View.exe" --project "%PROJ%" --endpoint %STUDIO500_VIEW_ENDPOINT% --read N7:0 N7:10 N7:11 B3:0/0 B3:0/2
endlocal
