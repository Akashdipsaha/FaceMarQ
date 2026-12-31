@echo off
title FaceMarQ
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0facemarq.ps1" check
echo.
pause
