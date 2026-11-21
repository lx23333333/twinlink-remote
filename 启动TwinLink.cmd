@echo off
setlocal enabledelayedexpansion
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
