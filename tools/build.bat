@echo off
REM LiveHelper build script
REM MUST use SDK 8.0.100 (8.0.404 has Workload bug -> MSB4276 silent failure)
setlocal
set "BASE=%~dp0..\..\_setup"

if not exist "%BASE%\dotnet100\dotnet.exe" (
    echo [ERROR] SDK not found: %BASE%\dotnet100\dotnet.exe
    exit /b 1
)

set "DOTNET_ROOT=%BASE%\dotnet100"
set "PATH=%DOTNET_ROOT%;%PATH%"
set "APPDATA=%BASE%\appdata\Roaming"
set "LOCALAPPDATA=%BASE%\appdata\Local"
set "DOTNET_CLI_HOME=%BASE%\clihome"
set "NUGET_PACKAGES=%BASE%\nuget100"
set "TEMP=%BASE%\temp"
set "TMP=%BASE%\temp"
set "DOTNET_NOLOGO=1"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1"

if not exist "%TEMP%" mkdir "%TEMP%"
if not exist "%NUGET_PACKAGES%" mkdir "%NUGET_PACKAGES%"

pushd "%~dp0.."
dotnet build LiveHelper.sln -c Release --nologo %*
set "RC=%ERRORLEVEL%"
popd

echo.
if %RC%==0 (echo [OK] build succeeded) else (echo [FAIL] exit code %RC%)
exit /b %RC%
