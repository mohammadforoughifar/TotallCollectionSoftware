@echo off
setlocal EnableExtensions
cd /d "%~dp0"
chcp 65001 >nul

rem ================================================================
rem  توقف سرویس TotallCollectionSoftware
rem  ۱) پروسهٔ ثبت‌شده در totall.pid
rem  ۲) اگر آن نبود، هر پروسهٔ Inventory.Api.exe
rem  ۳) و در پایان آزادسازی پورت 8181/5443 اگر هنوز شنونده داشت
rem ================================================================

set "STOPPED=0"

if exist "totall.pid" (
  set /p APP_PID=<totall.pid
  if not "%APP_PID%"=="" (
    tasklist /FI "PID eq %APP_PID%" /NH 2>nul | find "%APP_PID%" >nul && (
      taskkill /PID %APP_PID% /T /F >nul 2>nul
      echo [OK] پروسهٔ %APP_PID% متوقف شد.
      set "STOPPED=1"
    )
  )
  del /q "totall.pid" >nul 2>nul
)

rem پروسه‌های جامانده با همین نام
tasklist /FI "IMAGENAME eq Inventory.Api.exe" /NH 2>nul | find /I "Inventory.Api.exe" >nul && (
  taskkill /IM Inventory.Api.exe /T /F >nul 2>nul
  echo [OK] نمونه‌های جاماندهٔ Inventory.Api.exe بسته شدند.
  set "STOPPED=1"
)

rem اگر پورت هنوز شنونده دارد (مثلاً نمونه‌ای با نام دیگر)
for /f "tokens=5" %%P in ('netstat -ano ^| findstr /R /C:"LISTENING" ^| findstr ":8181"') do (
  echo [WARN] پورت 8181 توسط PID %%P گرفته شده است؛ در حال بستن...
  taskkill /PID %%P /T /F >nul 2>nul
  set "STOPPED=1"
)
for /f "tokens=5" %%P in ('netstat -ano ^| findstr /R /C:"LISTENING" ^| findstr ":5443"') do (
  echo [WARN] پورت 5443 توسط PID %%P گرفته شده است؛ در حال بستن...
  taskkill /PID %%P /T /F >nul 2>nul
  set "STOPPED=1"
)

if "%STOPPED%"=="0" echo [!] چیزی برای توقف پیدا نشد؛ سامانه احتمالاً از قبل خاموش است.
echo.
echo پایان. برای اجرای دوباره: start.bat
endlocal
