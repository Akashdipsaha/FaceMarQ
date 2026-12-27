@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0facemarq.ps1" start
if errorlevel 1 pause
