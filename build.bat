@echo off
setlocal
set "DOTNET=D:\dotnet8\dotnet.exe"
if not exist "%DOTNET%" (
    echo [ERROR] .NET 8 SDK not found at %DOTNET%
    exit /b 1
)
set "ROOT=D:\LiveHelper"
set "OUT=%ROOT%\src\LiveHelper\bin\Release\net8.0-windows"
echo Building Release...
"%DOTNET%" build "%ROOT%\LiveHelper.sln" -c Release --nologo
if errorlevel 1 (
    echo BUILD FAILED
    exit /b 1
)

echo Deploying plugins to %OUT%\plugins ...
for %%P in (AutoReply DanmakuTts LivePanel QueueUp Stats Viewers VotePoll) do (
    if not exist "%OUT%\plugins\%%P" mkdir "%OUT%\plugins\%%P"
    copy /Y "%ROOT%\src\plugins\%%P\bin\Release\net8.0-windows\%%P.dll" "%OUT%\plugins\%%P\" >nul
    if exist "%ROOT%\src\plugins\%%P\plugin.json" copy /Y "%ROOT%\src\plugins\%%P\plugin.json" "%OUT%\plugins\%%P\" >nul
)
echo Done.
