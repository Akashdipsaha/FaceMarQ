@echo off
title FaceMarq
rem asks Windows for administrator rights once, then goes on in the new window
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  if errorlevel 1 (
    echo FaceMarq was not installed, because Windows did not get your permission.
    pause
  )
  exit /b
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0facemarq.ps1" install
echo.
pause
