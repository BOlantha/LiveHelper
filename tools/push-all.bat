@echo off
chcp 65001 >nul
cd /d "%~dp0"

echo ============================================
echo   推送到 GitHub 和 Gitee
echo ============================================
echo.

echo [1/2] GitHub...
git push origin main
if errorlevel 1 (
    echo       [失败] GitHub 推送出错
    echo       检查 SSH 连接: ssh -T git@github.com
    echo.
) else (
    echo       完成
)
echo.

echo [2/2] Gitee...
git push gitee main
if errorlevel 1 (
    echo       [失败] Gitee 推送出错
    echo       可能是未登录，执行一次:  git push gitee main
    echo       然后输入 Gitee 用户名和密码（或私人令牌）
    echo.
) else (
    echo       完成
)

echo.
echo ============================================
echo   结束
echo ============================================
pause
