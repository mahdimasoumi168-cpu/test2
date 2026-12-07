@echo off
setlocal
cd /d "%~dp0"
if exist "publish\NobatYar.exe" (
  start "" "publish\NobatYar.exe"
  exit /b 0
)
if exist "NobatYar.exe" (
  start "" "NobatYar.exe"
  exit /b 0
)
echo NobatYar.exe was not found.
echo First run build.bat and wait for a successful build.
pause
