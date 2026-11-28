@echo off
setlocal enabledelayedexpansion
if exist "%~dp0dist\TwinLink\TwinLink.exe" (
  echo Launching %~dp0dist\TwinLink\TwinLink.exe
  start "" "%~dp0dist\TwinLink\TwinLink.exe"
  exit /b 0
)
set "exe="
for /f "delims=" %%d in ('dir /b /ad /o-n "%~dp0dist\TwinLink-*" 2^>nul') do (
  if not defined exe set "exe=%~dp0dist\%%d\TwinLink.exe"
)
if not defined exe (
  echo No build found under dist\. Run build.cmd first.
  pause
  exit /b 1
)
echo Launching !exe!
start "" "!exe!"
