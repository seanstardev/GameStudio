@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0view-alignment.ps1"
if errorlevel 1 pause
