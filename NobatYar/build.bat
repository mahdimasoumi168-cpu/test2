@echo off
setlocal
cd /d "%~dp0"
echo ==========================================
echo  NobatYar - Windows x64 Release Build
echo ==========================================
where dotnet >nul 2>nul
if errorlevel 1 (
  echo .NET SDK not found. Install .NET 8 SDK or newer, then retry.
  pause
  exit /b 1
)
dotnet --info
if errorlevel 1 goto failed
dotnet restore NobatYar.csproj
if errorlevel 1 goto failed
dotnet publish NobatYar.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o "%~dp0publish"
if errorlevel 1 goto failed
echo.
echo Build completed. Output: %~dp0publish\NobatYar.exe
echo Note: Microsoft Edge WebView2 Runtime must be installed for the embedded browser.
pause
exit /b 0
:failed
echo.
echo BUILD FAILED. Copy the full error text and send it for diagnosis.
pause
exit /b 1
