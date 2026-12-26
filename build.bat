@echo off
setlocal

echo ===================================================
echo  RetroBat LedManager - Build Release
echo ===================================================
echo.

call "%~dp0build-LedManager.bat" --no-pause
if %ERRORLEVEL% neq 0 (
    echo.
    echo [ERROR] Build LedManager.exe en echec.
    pause
    exit /b %ERRORLEVEL%
)

call "%~dp0build-PicoCommandSender.bat" --no-pause
if %ERRORLEVEL% neq 0 (
    echo.
    echo [ERROR] Build PicoCommandSender.exe en echec.
    pause
    exit /b %ERRORLEVEL%
)

dotnet publish "%~dp0src\Gp2040CommandSender" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o "%~dp0.temp\hlp"
if errorlevel 1 exit /b 1
copy /Y "%~dp0.temp\hlp\Gp2040CommandSender.exe" "%~dp0" >nul
if errorlevel 1 exit /b 1

call "%~dp0build-Setup.bat" --no-pause
if %ERRORLEVEL% neq 0 (
    echo.
    echo [ERROR] Build LedManagerSetup.exe en echec.
    pause
    exit /b %ERRORLEVEL%
)

echo.
echo ===================================================
echo  Build termine avec succes !
echo  Lancez LedManager.exe depuis la racine.
echo ===================================================
echo.
pause
