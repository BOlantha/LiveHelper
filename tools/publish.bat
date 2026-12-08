@echo off
chcp 65001 >nul
setlocal enabledelayedexpansion

REM ────────────────────────────────────────────────────────────
REM  LiveHelper 发布脚本：编译 → 收集文件 → 生成安装包
REM
REM  产出：
REM    dist\LiveHelper-<版本>-setup.exe    安装包（推荐分发）
REM    dist\LiveHelper-<版本>-portable.zip 免安装版
REM ────────────────────────────────────────────────────────────

cd /d "%~dp0"

REM 版本号从 csproj 读，避免手改两处
for /f "tokens=2 delims=<>" %%a in ('findstr /C:"<Version>" src\LiveHelper\LiveHelper.csproj') do set "VER=%%a"
if "%VER%"=="" (
    echo [错误] 读不到版本号
    exit /b 1
)

echo.
echo ============================================
echo   LiveHelper 发布  v%VER%
echo ============================================
echo.

set "DOTNET=C:\Users\Administrator\Desktop\sdk\_setup\dotnet100\dotnet.exe"
if not exist "%DOTNET%" set "DOTNET=dotnet"

set "STAGE=%CD%\dist\stage"
set "DIST=%CD%\dist"

REM ── 清理 ──
if exist "%DIST%" rmdir /s /q "%DIST%" 2>nul
mkdir "%STAGE%" 2>nul

REM ── 编译 ──
echo [1/5] 编译（Release）...
"%DOTNET%" build LiveHelper.sln -c Release -v q --nologo > "%TEMP%\lh_build.log" 2>&1
if errorlevel 1 (
    echo.
    echo [失败] 编译出错，详情：
    type "%TEMP%\lh_build.log"
    exit /b 1
)
echo       完成

REM ── 收集主程序 ──
echo [2/5] 收集主程序...
set "MAINBIN=src\LiveHelper\bin\Release\net8.0-windows"
if not exist "%MAINBIN%\LiveHelper.exe" (
    echo [失败] 找不到 %MAINBIN%\LiveHelper.exe
    exit /b 1
)

xcopy "%MAINBIN%\*.exe" "%STAGE%\" /Y /Q >nul 2>&1
xcopy "%MAINBIN%\*.dll" "%STAGE%\" /Y /Q >nul 2>&1
xcopy "%MAINBIN%\*.json" "%STAGE%\" /Y /Q >nul 2>&1
REM 不要 runtimeconfig.dev.json（开发用配置）
if exist "%STAGE%\LiveHelper.runtimeconfig.dev.json" del "%STAGE%\LiveHelper.runtimeconfig.dev.json"

REM ── 收集插件 ──
echo [3/5] 收集插件...
mkdir "%STAGE%\plugins" 2>nul

for %%P in (Viewers LivePanel DanmakuTts AutoReply Stats) do (
    set "PBIN=src\plugins\%%P\bin\Release\net8.0-windows"
    if exist "!PBIN!\%%P.dll" (
        mkdir "%STAGE%\plugins\%%P" 2>nul
        xcopy "!PBIN!\%%P.dll" "%STAGE%\plugins\%%P\" /Y /Q >nul 2>&1
        if exist "src\plugins\%%P\plugin.json" (
            xcopy "src\plugins\%%P\plugin.json" "%STAGE%\plugins\%%P\" /Y /Q >nul 2>&1
        )
        echo       插件 %%P
    ) else (
        echo       [警告] 插件 %%P 未编译
    )
)

REM 插件目录说明
if exist "src\plugins\readme.txt" (
    xcopy "src\plugins\readme.txt" "%STAGE%\plugins\" /Y /Q >nul 2>&1
)

REM ── 文档 ──
echo [4/5] 复制文档...
if exist README.md xcopy README.md "%STAGE%\" /Y /Q >nul 2>&1
if exist LICENSE   xcopy LICENSE   "%STAGE%\" /Y /Q >nul 2>&1

REM ── 打包 ──
echo [5/5] 生成安装包...

REM 检查运行时安装包（不在 git 里，需要单独下载）
if not exist "installer\prereq\windowsdesktop-runtime-*-win-x64.exe" (
    echo       [提示] 缺 .NET 运行时安装包，正在下载...
    powershell -NoProfile -ExecutionPolicy Bypass -File "installer\fetch-prereq.ps1"
)

REM 找 Inno Setup
set "ISCC="
if exist "%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe" set "ISCC=%LOCALAPPDATA%\Programs\Inno Setup 6\ISCC.exe"
if exist "%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles(x86)%\Inno Setup 6\ISCC.exe"
if exist "%ProgramFiles%\Inno Setup 6\ISCC.exe" set "ISCC=%ProgramFiles%\Inno Setup 6\ISCC.exe"

if "%ISCC%"=="" (
    echo       [跳过] 没装 Inno Setup，只生成便携版
    echo              下载地址: https://jrsoftware.org/isdl.php
) else (
    "%ISCC%" /DMyAppVersion=%VER% /DStageDir="..\dist\stage" /DOutDir="..\dist" installer\setup.iss > "%TEMP%\lh_iss.log" 2>&1
    if errorlevel 1 (
        echo       [失败] Inno Setup 出错：
        type "%TEMP%\lh_iss.log"
    ) else (
        echo       安装包已生成
    )
)

REM ── 便携版 zip ──
where 7z >nul 2>&1
if not errorlevel 1 (
    7z a -tzip "%DIST%\LiveHelper-%VER%-portable.zip" "%STAGE%\*" >nul 2>&1
    echo       便携版已生成
) else (
    echo       [跳过] 没装 7-Zip，不生成 zip
)

echo.
echo ============================================
echo   完成！产物在 dist\
echo ============================================
dir /b "%DIST%" 2>nul

echo.
pause
