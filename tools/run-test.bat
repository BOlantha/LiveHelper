@echo off
REM Run Core tests
REM   run-test.bat              all (room 5050)
REM   run-test.bat area         area list
REM   run-test.bat stream <id>  stream key
REM   run-test.bat viewers <id> online viewers
REM   run-test.bat session <id> full session + plugins
setlocal
set "BASE=%~dp0..\..\_setup"
set "DOTNET_ROOT=%BASE%\dotnet100"
set "PATH=%DOTNET_ROOT%;%PATH%"
set "TEMP=%BASE%\temp"
set "TMP=%BASE%\temp"

set "EXE=%~dp0..\src\CoreTest\bin\Release\net8.0-windows\CoreTest.exe"

if not exist "%EXE%" (
    echo [ERROR] not found: %EXE%
    echo         run build.bat first
    exit /b 1
)

if not exist "%TEMP%" mkdir "%TEMP%"
"%EXE%" %*
exit /b %ERRORLEVEL%
