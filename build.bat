@echo off
setlocal
cd /d "%~dp0"

set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
"%DOTNET%" --list-sdks 2>nul | findstr /b "8. 9. 10." >nul
if errorlevel 1 winget install -e --id Microsoft.DotNet.SDK.8 --accept-source-agreements --accept-package-agreements
"%DOTNET%" --list-sdks 2>nul | findstr /b "8. 9. 10." >nul
if errorlevel 1 goto :fail

"%DOTNET%" publish src\Checkpoint.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o publish
if errorlevel 1 goto :fail
if not exist dist mkdir dist
copy /y publish\Checkpoint.exe dist\Checkpoint-Portable.exe >nul
if errorlevel 1 goto :fail

call :findiscc
if not defined ISCC winget install -e --id JRSoftware.InnoSetup --accept-source-agreements --accept-package-agreements
call :findiscc
if not defined ISCC goto :fail
"%ISCC%" setup.iss
if errorlevel 1 goto :fail

echo.
echo TAMAM: dist\Checkpoint-Portable.exe ve dist\Checkpoint-Setup.exe
pause
exit /b 0

:findiscc
set "ISCC="
if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"
if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
exit /b 0

:fail
echo.
echo HATA: derleme tamamlanamadi. Yukaridaki mesaja bakin.
pause
exit /b 1
