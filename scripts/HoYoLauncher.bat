@echo off
setlocal
if exist "%~dp0hoyo-launcher.exe" (
    start "" "%~dp0hoyo-launcher.exe"
    exit /b 0
)
if exist "%~dp0..\HoYoLauncher.bat" (
    call "%~dp0..\HoYoLauncher.bat"
    exit /b %errorlevel%
)
echo Khong tim thay hoyo-launcher.exe. Hay build ban Rust truoc.
pause
exit /b 1
