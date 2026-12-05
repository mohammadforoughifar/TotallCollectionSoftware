@echo off
setlocal EnableExtensions
cd /d "%~dp0"
chcp 65001 >nul

rem ================================================================
rem  TotallCollectionSoftware — راه‌اندازی سرور روی Windows
rem  آدرس سامانه : http://192.168.30.108:8181
rem  HTTPS داخلی : https://192.168.30.108:5443  (برای اعلان سیستمی)
rem  SQL Server  : 192.168.30.108,1433  (کاربر sa)
rem ================================================================

set "ASPNETCORE_ENVIRONMENT=Production"
set "ASPNETCORE_URLS=http://192.168.30.108:8181"
set "ConnectionStrings__Default=Server=192.168.30.108,1433;Database=InventoryDb;User Id=sa;Password=Mohammad@011700;Persist Security Info=True;TrustServerCertificate=True;Encrypt=False;MultipleActiveResultSets=True"
set "DOTNET_PRINT_TELEMETRY_MESSAGE=false"
set "DOTNET_ENVIRONMENT=Production"

if not exist "logs" mkdir "logs"

rem ---------- ۱) آیا نسخهٔ قبلی در حال اجراست؟ ----------
set "RUNNING_PID="
if exist "totall.pid" (
  set /p OLD_PID=<totall.pid
  if not "%OLD_PID%"=="" (
    tasklist /FI "PID eq %OLD_PID%" /NH 2>nul | find "%OLD_PID%" >nul && set "RUNNING_PID=%OLD_PID%"
  )
)
if defined RUNNING_PID (
  echo [ERROR] سامانه از قبل در حال اجراست ^(PID=%RUNNING_PID%^).
  echo         برای اجرای دوباره اول stop.bat را اجرا کنید.
  pause
  exit /b 1
)
if exist "totall.pid" del /q "totall.pid" >nul 2>nul

rem ---------- ۲) پورت 8181 آزاد است؟ (جلوی خطای address already in use) ----------
netstat -ano | findstr /R /C:"LISTENING" | findstr ":8181" >nul 2>nul
if not errorlevel 1 (
  echo [ERROR] پورت 8181 همین حالا توسط برنامهٔ دیگری اشغال است:
  netstat -ano ^| findstr ":8181"
  echo         یا آن برنامه را ببندید یا در همین فایل مقدار ASPNETCORE_URLS را عوض کنید.
  pause
  exit /b 1
)

rem ---------- ۳) اجرای برنامه ----------
set "APPDIR=%~dp0publish\app"
if not exist "%APPDIR%\Inventory.Api.exe" (
  echo [1/1] نسخهٔ منتشرشده پیدا نشد؛ ابتدا publish-server.bat را اجرا کنید...
  call "%~dp0publish-server.bat" onprem
  if errorlevel 1 (
    echo [ERROR] انتشار ناموفق بود. پیام بالای همین پنجره را بخوانید.
    pause
    exit /b 1
  )
)

echo در حال اجرا: %APPDIR%\Inventory.Api.exe
powershell -NoProfile -ExecutionPolicy Bypass -Command "$p = Start-Process -FilePath '%APPDIR%\Inventory.Api.exe' -WorkingDirectory '%APPDIR%' -PassThru -WindowStyle Hidden -RedirectStandardOutput '%~dp0logs\server.log' -RedirectStandardError '%~dp0logs\server-error.log'; Set-Content -Path '%~dp0totall.pid' -Value $p.Id -Encoding ascii"
if errorlevel 1 (
  echo [ERROR] اجرای برنامه ناموفق بود. logs\server-error.log را ببینید.
  pause
  exit /b 1
)

rem ---------- ۴) انتظار کوتاه و بررسی سلامت ----------
echo در حال بررسی سلامت سرویس...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ok=$false; for($i=0;$i -lt 30;$i++){ try{ $r=Invoke-WebRequest -UseBasicParsing -TimeoutSec 2 'http://192.168.30.108:8181/api/health'; if($r.StatusCode -eq 200){ $ok=$true; break } }catch{ Start-Sleep -Seconds 2 } }; if($ok){ Write-Host '[OK] سرویس بالا آمد.' -ForegroundColor Green } else { Write-Host '[WARN] سرویس پاسخ نداد؛ logs\server-error.log را ببینید.' -ForegroundColor Yellow }"
if errorlevel 1 echo [WARN] بررسی سلامت انجام نشد.

echo.
echo ================================================================
echo  آدرس سامانه : http://192.168.30.108:8181
echo  سلامت      : http://192.168.30.108:8181/api/health
echo  HTTPS       : https://192.168.30.108:5443   (اعلان سیستمی)
echo  لاگ‌ها       : logs\server.log  و  logs\server-error.log
echo  توقف        : stop.bat
echo ================================================================
echo.
echo اگر صفحه باز نشد: فایروال ویندوز باید TCP 8181 (و 5443 برای HTTPS) را باز کند،
echo و SQL Server روی 192.168.30.108 باید ورود sa با احراز هویت SQL را بپذیرد.
pause >nul
endlocal
