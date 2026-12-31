@echo off
title FaceMarq
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0facemarq.ps1" stop -Trial
echo.
pause
