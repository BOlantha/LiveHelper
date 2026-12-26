@echo off
setlocal EnableExtensions EnableDelayedExpansion

REM LiveHelper release packaging script (ASCII only for cmd compatibility)
REM Outputs: dist\LiveHelper-<VER>-setup.exe and dist\LiveHelper-<VER>-portable.zip

cd /d "%~dp0.."

set "VER="
for /f "tokens=2 delims=<> " %%a in ('findstr /C:"<Version>" src\LiveHelper\LiveHelper.csproj') do set "VER=%%a"
if not defined VER (
    echo [ERROR] Cannot read Version from src\LiveHelper\LiveHelper.csproj
    exit /b 1
)

echo.
echo ============================================
echo   LiveHelper release  v%VER%
echo ============================================
echo.

set "DOTNET=C:\Users\Administrator\Desktop\sdk\_setup\dotnet100\dotnet.exe"
if exist "%DOTNET%" (
    set "DOTNET_ROOT=C:\Users\Administrator\Desktop\sdk\_setup\dotnet100"
    set "PATH=%DOTNET_ROOT%;%PATH%"
    set "DOTNET_CLI_HOME=C:\Users\Administrator\Desktop\sdk\_setup\clihome"
    set "NUGET_PACKAGES=C:\Users\Administrator\Desktop\sdk\_setup\nuget100"
    set "DOTNET_NOLOGO=1"
    set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
) else (
    set "DOTNET=dotnet"
)

set "STAGE=%CD%\dist\stage"
set "DIST=%CD%\dist"
set "MAINBIN=src\LiveHelper\bin\Release\net8.0-windows"

if not exist "%DIST%" mkdir "%DIST%"
if exist "%STAGE%" rmdir /s /q "%STAGE%"
mkdir "%STAGE%" 2>nul

echo [1/5] Build Release...
"%DOTNET%" build LiveHelper.sln -c Release -v q --nologo > "%TEMP%\lh_build.log" 2>&1
if errorlevel 1 (
    echo.
    echo [FAILED] Build failed:
    type "%TEMP%\lh_build.log"
    exit /b 1
)
echo        OK

echo [2/5] Collect main program...
if not exist "%MAINBIN%\LiveHelper.exe" (
    echo [FAILED] %MAINBIN%\LiveHelper.exe not found
    exit /b 1
)
xcopy "%MAINBIN%\*.exe" "%STAGE%\" /Y /Q >nul 2>&1
xcopy "%MAINBIN%\*.dll" "%STAGE%\" /Y /Q >nul 2>&1
xcopy "%MAINBIN%\*.json" "%STAGE%\" /Y /Q >nul 2>&1
xcopy "%MAINBIN%\*.md" "%STAGE%\" /Y /Q >nul 2>&1
if exist "%STAGE%\LiveHelper.runtimeconfig.dev.json" del "%STAGE%\LiveHelper.runtimeconfig.dev.json"

echo [3/5] Collect plugins...
mkdir "%STAGE%\plugins" 2>nul
for %%P in (Viewers LivePanel DanmakuTts AutoReply Stats QueueUp VotePoll) do (
    set "PBIN=src\plugins\%%P\bin\Release\net8.0-windows"
    if exist "!PBIN!\%%P.dll" (
        mkdir "%STAGE%\plugins\%%P" 2>nul
        xcopy "!PBIN!\%%P.dll" "%STAGE%\plugins\%%P\" /Y /Q >nul 2>&1
        if exist "src\plugins\%%P\plugin.json" (
            xcopy "src\plugins\%%P\plugin.json" "%STAGE%\plugins\%%P\" /Y /Q >nul 2>&1
        )
        echo        plugin %%P
    ) else (
        echo       [WARN] plugin %%P was not built
    )
)

if exist "src\plugins\readme.txt" (
    xcopy "src\plugins\readme.txt" "%STAGE%\plugins\" /Y /Q >nul 2>&1
)
REM DanmakuTts loads System.Speech from its own plugin folder (not the app dir)
if exist "%MAINBIN%\System.Speech.dll" if exist "%STAGE%\plugins\DanmakuTts" xcopy "%MAINBIN%\System.Speech.dll" "%STAGE%\plugins\DanmakuTts\" /Y /Q >nul 2>&1

echo [4/5] Copy docs...
if exist README.md xcopy README.md "%STAGE%\" /Y /Q >nul 2>&1
if exist LICENSE   xcopy LICENSE   "%STAGE%\" /Y /Q >nul 2>&1
if exist DISCLAIMER.md if not exist "%STAGE%\DISCLAIMER.md" xcopy DISCLAIMER.md "%STAGE%\" /Y /Q >nul 2>&1

echo [5/5] Create installer...
if not exist "installer\prereq\windowsdesktop-runtime-*-win-x64.exe" (
    echo       [INFO] .NET runtime installer missing, downloading...
    powershell -NoProfile -ExecutionPolicy Bypass -File "installer\fetch-prereq.ps1"
)

set "ISCC="
if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"

if not defined ISCC (
    echo       [SKIP] Inno Setup not found, installer not generated
) else (
    "%ISCC%" /DMyAppVersion=%VER% /DStageDir="%STAGE%" /DOutDir="%DIST%" installer\setup.iss > "%TEMP%\lh_iss.log" 2>&1
    if errorlevel 1 (
        echo       [FAILED] Inno Setup error:
        type "%TEMP%\lh_iss.log"
        exit /b 1
    )
    echo       Installer generated: dist\LiveHelper-%VER%-setup.exe
)

echo Creating portable zip...
where 7z >nul 2>&1
if not errorlevel 1 (
    7z a -tzip "%DIST%\LiveHelper-%VER%-portable.zip" "%STAGE%\*" >nul 2>&1
) else (
    powershell -NoProfile -Command "Compress-Archive -Path '%STAGE%\*' -DestinationPath '%DIST%\LiveHelper-%VER%-portable.zip' -Force"
)
if exist "%DIST%\LiveHelper-%VER%-portable.zip" echo       Portable zip generated.

echo.
echo ============================================
echo   Done. Output in dist\
echo ============================================
dir /b "%DIST%" 2>nul

if not defined LIVEHELPER_NOPAUSE pause
exit /b 0
