@echo off
setlocal
cd /d "%~dp0"
if exist "%~dp0artifacts\HoYo_Launcher\hoyo-launcher.exe" (
    start "" "%~dp0artifacts\HoYo_Launcher\hoyo-launcher.exe"
    exit /b 0
)
if exist "%~dp0src-tauri\target\release\hoyo-launcher.exe" (
    start "" "%~dp0src-tauri\target\release\hoyo-launcher.exe"
    exit /b 0
)
echo Chua co ban build Rust. Dang build launcher...
call npm.cmd install
if errorlevel 1 goto failed
call npm.cmd run desktop:build
if errorlevel 1 goto failed
start "" "%~dp0src-tauri\target\release\hoyo-launcher.exe"
exit /b 0
:failed
echo Khong the build launcher. Kiem tra thong bao loi phia tren.
pause
exit /b 1
