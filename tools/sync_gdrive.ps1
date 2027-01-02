param(
    [string]$FileId = "1cd37Ihf9EtMes-1lV0lZzJsP4abUt5tN",
    [string]$SdkRoot = "C:\Users\Administrator\Desktop\sdk"
)

$ErrorActionPreference = "Stop"
$stage = Join-Path $env:TEMP "livehelper_gdrive_stage"
$zip = Join-Path $env:TEMP "sdk-clean-latest.zip"

if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
if (Test-Path $zip) { Remove-Item $zip -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

Write-Host "[1/2] Packing clean sdk..."
robocopy $SdkRoot $stage /E /XD _setup _tmp _installtest2 bin obj dist .vs .git /XF *.pdb *.user /NFL /NDL /NJH /NJS /NP | Out-Null
Compress-Archive -Path "$stage\*" -DestinationPath $zip -CompressionLevel Optimal
Remove-Item $stage -Recurse -Force

$sz = [math]::Round((Get-Item $zip).Length / 1MB, 2)
Write-Host "[2/2] Updating Google Drive ($FileId, $sz MB)..."
gdrive mutate update $FileId $zip
$code = $LASTEXITCODE
Remove-Item $zip -Force -ErrorAction SilentlyContinue
if ($code -ne 0) { exit $code }
Write-Host "Done."
