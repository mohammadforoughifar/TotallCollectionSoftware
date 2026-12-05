@echo off
rem ============================================================
rem  TotallCollectionSoftware - Server stop  (ASCII only on purpose)
rem ============================================================
setlocal EnableExtensions
cd /d "%~dp0"
title TotallCollectionSoftware Server - stop

echo Stopping service...
set "STOPPED=0"

tasklist /FI "IMAGENAME eq Inventory.Api.exe" /NH 2>nul | find /I "Inventory.Api.exe" >nul
if not errorlevel 1 (
  taskkill /IM Inventory.Api.exe /T /F >nul 2>nul
  echo [OK] Inventory.Api.exe stopped.
  set "STOPPED=1"
)

for /f "tokens=5" %%P in ('netstat -ano ^| findstr /R /C:"LISTENING" ^| findstr ":8181"') do (
  echo [WARN] Port 8181 is held by PID %%P - closing it.
  taskkill /PID %%P /T /F >nul 2>nul
  set "STOPPED=1"
)
for /f "tokens=5" %%P in ('netstat -ano ^| findstr /R /C:"LISTENING" ^| findstr ":5443"') do (
  echo [WARN] Port 5443 is held by PID %%P - closing it.
  taskkill /PID %%P /T /F >nul 2>nul
  set "STOPPED=1"
)

if "%STOPPED%"=="0" echo [!] Nothing was running.
echo.
echo Done.
echo Press any key to close this window.
pause >nul
endlocal
