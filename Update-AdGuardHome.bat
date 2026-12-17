@echo off
rem ============================================================
rem  AdGuard Home updater launcher
rem  Double-click to run. Elevation is requested by the .ps1.
rem  Script: Update-AdGuardHome.ps1 (same folder as this .bat)
rem ============================================================
title AdGuard Home Update
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Update-AdGuardHome.ps1"
exit /b
