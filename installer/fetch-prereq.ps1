# 下载打包需要的 .NET 8 运行时安装包
#
# 为什么不把这个 56MB 的 exe 放进 git：
#   仓库会变得很大，每次 clone 都要拉一遍。
#   改成用这个脚本按需下载，下载后 publish.bat 会自动打包进去。

$ErrorActionPreference = 'Stop'

$dir = Join-Path $PSScriptRoot 'prereq'
New-Item -ItemType Directory -Force -Path $dir | Out-Null

$version = '8.0.11'
$file = "windowsdesktop-runtime-$version-win-x64.exe"
$out = Join-Path $dir $file

if (Test-Path $out) {
    $mb = [math]::Round((Get-Item $out).Length / 1MB, 1)
    Write-Output "已存在: $file ($mb MB)"
    exit 0
}

# 微软官方 CDN（aka.ms 会跳转，这里直接用最终地址）
$url = "https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/$version/$file"

Write-Output "下载 .NET $version 桌面运行时（约 56MB）..."
Write-Output "来源: $url"

$ProgressPreference = 'SilentlyContinue'
$sw = [System.Diagnostics.Stopwatch]::StartNew()

try {
    # WebClient 比 Invoke-WebRequest 快得多（后者对大文件很慢）
    (New-Object System.Net.WebClient).DownloadFile($url, $out)
}
catch {
    Write-Output "下载失败: $($_.Exception.Message)"
    Write-Output ""
    Write-Output "可以手动下载后放到: $dir"
    Write-Output "  https://dotnet.microsoft.com/download/dotnet/8.0"
    Write-Output "  选「.NET Desktop Runtime 8.0.x」→ Windows x64"
    exit 1
}

$sw.Stop()

# 验证签名，确认是微软官方原版
$sig = Get-AuthenticodeSignature $out
if ($sig.Status -ne 'Valid') {
    Write-Output "⚠ 签名验证失败: $($sig.Status)"
    Write-Output "  可能下载损坏，删掉重试"
    Remove-Item $out -Force
    exit 1
}

$mb = [math]::Round((Get-Item $out).Length / 1MB, 1)
Write-Output ""
Write-Output "完成: $file ($mb MB, $([math]::Round($sw.Elapsed.TotalSeconds,1)) 秒)"
Write-Output "签名: $($sig.SignerCertificate.Subject)"
