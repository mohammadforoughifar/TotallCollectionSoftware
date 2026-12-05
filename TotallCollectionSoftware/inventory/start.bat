@echo off
rem ============================================================
rem  TotallCollectionSoftware - Server start
rem  (ASCII-only on purpose: cmd.exe cannot parse UTF-8 .bat
rem   files that contain Persian text, and closes the window)
rem
rem  HTTP  : http://192.168.30.108:8181
rem  HTTPS : https://192.168.30.108:5443
rem  SQL   : 192.168.30.108,1433   user sa
rem ============================================================
setlocal EnableExtensions
cd /d "%~dp0"
title TotallCollectionSoftware Server

set "ASPNETCORE_ENVIRONMENT=Production"
set "ASPNETCORE_URLS=http://192.168.30.108:8181"
set "ConnectionStrings__Default=Server=192.168.30.108,1433;Database=InventoryDb;User Id=sa;Password=Mohammad@011700;Persist Security Info=True;TrustServerCertificate=True;Encrypt=False;MultipleActiveResultSets=True"
set "DOTNET_PRINT_TELEMETRY_MESSAGE=false"
rem Keep JWT/attachment keys and logs outside the app folder so a redeploy never wipes them.
if not defined TOTALL_DATA_ROOT set "TOTALL_DATA_ROOT=%ProgramData%\Totall"

if not exist "logs" mkdir "logs" 2>nul

echo ============================================================
echo  HTTP  : http://192.168.30.108:8181
echo  HTTPS : https://192.168.30.108:5443
echo  SQL   : 192.168.30.108,1433  (sa)
echo  DATA  : %TOTALL_DATA_ROOT%
echo ============================================================
echo.

rem ---------- 1) files present? ----------
if not exist "publish\app\Inventory.Api.exe" (
  echo [INFO] No published build found - publishing from source now...
  call "%~dp0publish-server.bat" onprem
  if errorlevel 1 (
    echo [ERROR] Publish failed. Read the message above.
    goto :hold
  )
)
cd /d "%~dp0publish\app"
if not exist "wwwroot\index.html" (
  echo [ERROR] wwwroot\index.html is missing - the web client was not deployed.
  goto :hold
)

rem ---------- 2) .NET 8 runtime? ----------
dotnet --list-runtimes 2>nul | find "Microsoft.AspNetCore.App 8." >nul
if errorlevel 1 (
  echo [ERROR] ASP.NET Core Runtime 8 is NOT installed.
  echo         Download: https://dotnet.microsoft.com/download/dotnet/8.0
  echo         Install:  "ASP.NET Core Runtime 8 - Windows Hosting Bundle" ^(or x64 Runtime^)
  goto :hold
)
echo [OK] .NET runtime found.

rem ---------- 3) already running / port busy? ----------
tasklist /FI "IMAGENAME eq Inventory.Api.exe" /NH 2>nul | find /I "Inventory.Api.exe" >nul
if not errorlevel 1 (
  echo [ERROR] The service is already running. Run stop.bat first.
  goto :hold
)
netstat -ano | findstr /R /C:"LISTENING" | findstr ":8181" >nul
if not errorlevel 1 (
  echo [ERROR] Port 8181 is already in use:
  netstat -ano ^| findstr ":8181"
  echo         Close that program (often an older copy of this app) or change ASPNETCORE_URLS.
  goto :hold
)
echo [OK] Port 8181 is free.

rem ---------- 4) SQL Server reachable? ----------
powershell -NoProfile -Command "if(Test-NetConnection -ComputerName 192.168.30.108 -Port 1433 -InformationLevel Quiet -WarningAction SilentlyContinue){exit 0}else{exit 1}"
if errorlevel 1 (
  echo [ERROR] Cannot reach SQL Server at 192.168.30.108:1433
  echo         Check: SQL service running, TCP/IP protocol enabled in SQL Server
  echo         Configuration Manager, firewall on 192.168.30.108 allows 1433.
  goto :hold
)
echo [OK] SQL Server 192.168.30.108:1433 reachable.

rem ---------- 5) data folder writable? (JWT + attachment keys live here) ----------
if not exist "%TOTALL_DATA_ROOT%\security" mkdir "%TOTALL_DATA_ROOT%\security" 2>nul
echo probe>"%TOTALL_DATA_ROOT%\security\.write-probe" 2>nul
if not exist "%TOTALL_DATA_ROOT%\security\.write-probe" (
  echo [ERROR] Cannot write to %TOTALL_DATA_ROOT%\security
  echo         Run this window as Administrator, or grant your user Modify rights, or set:
  echo             set TOTALL_DATA_ROOT=D:\Totall\data
  goto :hold
)
del "%TOTALL_DATA_ROOT%\security\.write-probe" >nul 2>nul
echo [OK] Data folder is writable.

echo.
echo Starting server... KEEP THIS WINDOW OPEN.
echo To stop: stop.bat  (or Ctrl+C here)
echo ------------------------------------------------------------
echo.

Inventory.Api.exe
set "CODE=%ERRORLEVEL%"

echo.
echo ============================================================
echo  The server process ended. Exit code: %CODE%
echo  Full error text: logs\server-error.log  and  startup-log.txt
echo  For a guided check run: diagnose.bat
echo ============================================================

:hold
echo.
echo Press any key to close this window.
pause >nul
endlocal
