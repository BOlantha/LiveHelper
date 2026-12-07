@echo off
chcp 65001 >nul
cd /d "%~dp0"

set MSG=%~1
if "%MSG%"=="" set MSG=自动备份

git add -A >nul 2>&1
if errorlevel 1 (
    echo [备份] 失败：git add 出错
    exit /b 1
)

git diff --cached --quiet >nul 2>&1
if not errorlevel 1 (
    echo [备份] 没有改动，跳过
    exit /b 0
)

git commit -m "%MSG%" >nul 2>&1
if errorlevel 1 (
    echo [备份] 失败：提交出错
    exit /b 1
)

echo [备份] 完成：%MSG%
git log --oneline -1
