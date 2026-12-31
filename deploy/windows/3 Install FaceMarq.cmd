@echo off
title FaceMarq
rem with administrator rights already: go on in this window
fltmc >nul 2>&1
if not errorlevel 1 (
  powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0facemarq.ps1" install -Pause
  exit /b
)
rem asks Windows for administrator rights once, and goes on in the window that opens then
set "FACEMARQ_SETUP=%~dp0facemarq.ps1"
powershell -NoProfile -Command "try { Start-Process powershell.exe -Verb RunAs -ArgumentList ('-NoProfile -ExecutionPolicy Bypass -File \"{0}\" install -Pause' -f $env:FACEMARQ_SETUP) } catch { exit 1 }"
if errorlevel 1 (
  echo FaceMarq was not installed, because Windows did not get your permission.
  pause
)
