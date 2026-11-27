@echo off
rem Starts MariaDB and the CraterNet web app.
rem Close this window (or press Ctrl+C) to stop the web app.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start-app.ps1" %*
pause
