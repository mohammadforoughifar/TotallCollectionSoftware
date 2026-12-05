@echo off
setlocal EnableExtensions
chcp 65001 >nul
rem ================================================================
rem  Inventory - database schema update (no server needed)
rem  Usage:  update-database.bat
rem
rem  What it does: runs "Inventory.Api.exe --update-database", which
rem  creates the database, all core/RADIS-HR/HRM tables, adds any
rem  missing columns to an existing database, and seeds defaults.
rem  Run it once after copying a new build to the server.
rem ================================================================
pushd "%~dp0" >nul

set "APP_DIR=%~dp0"
rem When this script sits outside the app folder, look in .\app too.
if not exist "%APP_DIR%Inventory.Api.exe" if not exist "%APP_DIR%Inventory.Api.dll" if exist "%APP_DIR%app\Inventory.Api.exe" set "APP_DIR=%~dp0app\"
if not exist "%APP_DIR%Inventory.Api.exe" if not exist "%APP_DIR%Inventory.Api.dll" if exist "%APP_DIR%inventory\publish\app\Inventory.Api.exe" set "APP_DIR=%~dp0inventory\publish\app\"

set "ENVIRONMENT_NAME=Production"
set "ASPNETCORE_ENVIRONMENT=Production"

echo [DB] Updating database schema in: %APP_DIR%

if exist "%APP_DIR%Inventory.Api.exe" (
    "%APP_DIR%Inventory.Api.exe" --update-database
    set "EXIT_CODE=%ERRORLEVEL%"
) else if exist "%APP_DIR%Inventory.Api.dll" (
    where dotnet >nul 2>nul
    if errorlevel 1 (
        echo [ERROR] .NET runtime not found. Install ASP.NET Core 8 Runtime x64 and retry.
        set "EXIT_CODE=2"
    ) else (
        dotnet "%APP_DIR%Inventory.Api.dll" --update-database
        set "EXIT_CODE=%ERRORLEVEL%"
    )
) else (
    echo [ERROR] Inventory.Api.exe / Inventory.Api.dll not found beside this script.
    echo         Copy update-database.bat into the folder that contains Inventory.Api.exe.
    set "EXIT_CODE=2"
)

echo.
if "%EXIT_CODE%"=="0" (
    echo [OK] Database schema is up to date.
) else (
    echo [ERROR] Database update failed with exit code %EXIT_CODE%.
    echo         Check the messages above and the connection string in appsettings.Production.json.
)
echo.
pause
popd >nul
exit /b %EXIT_CODE%
