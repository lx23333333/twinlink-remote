@echo off
cd /d "%~dp0"
echo Building TwinLink 1.6.1 ...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Build.ps1"
if errorlevel 1 goto failed
echo.
echo BUILD OK   -^>  dist\TwinLink-1.6.1 (and dist\TwinLink)
echo ZIP        -^>  dist\TwinLink-Windows.zip
echo.
goto done
:failed
echo.
echo BUILD FAILED - copy the error text above and send it back.
echo.
:done
pause
