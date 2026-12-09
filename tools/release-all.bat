@echo off
chcp 65001 >nul
setlocal

REM ============================================================
REM  LiveHelper 一键发布
REM
REM  用法：
REM    release-all.bat <github_token> <gitee_token>
REM
REM  没给参数时会交互提示输入（输入内容不回显）
REM ============================================================

cd /d "%~dp0.."

set "PY=C:\Users\Administrator\.dsh\dsh-runtimes\dsh-primary-runtime\dependencies\python\python.exe"
if not exist "%PY%" set "PY=python"

set "GH_TOKEN=%~1"
set "GT_TOKEN=%~2"

if "%GH_TOKEN%"=="" (
    echo.
    echo 需要 GitHub 私人令牌（ghp_ 开头，classic token，勾选 repo）
    set /p GH_TOKEN="GitHub token: "
)

if "%GT_TOKEN%"=="" (
    echo.
    echo 需要 Gitee 私人令牌（勾选 projects）
    set /p GT_TOKEN="Gitee token: "
)

if "%GH_TOKEN%"=="" goto :notoken
if "%GT_TOKEN%"=="" goto :notoken

echo.
"%PY%" "tools\release.py" "%GH_TOKEN%" "%GT_TOKEN%"

echo.
pause
exit /b 0

:notoken
echo.
echo [错误] 令牌不能为空
pause
exit /b 1
