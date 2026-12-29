# Inno Setup SignTool wrapper. Inno invokes: powershell -NoProfile -ExecutionPolicy Bypass -File sign-inno.ps1 $f
# Signing parameters are passed through environment variables set by build.ps1:
# TYPEFIXER_SIGN_MODE, TYPEFIXER_SIGN_PFX, TYPEFIXER_SIGN_PFX_PASSWORD, TYPEFIXER_SIGN_THUMBPRINT,
# TYPEFIXER_SIGN_TIMESTAMP_URL, TYPEFIXER_SIGN_NO_TIMESTAMP.
param(
    [Parameter(Position = 0)]
    [string]$FilePath,
    [Parameter(ValueFromRemainingArguments = $true)]
    [string[]]$Rest
)

$ErrorActionPreference = "Stop"
if ([string]::IsNullOrWhiteSpace($FilePath)) {
    Write-Output "SIGN_INNO_ERROR missing file path"
    exit 2
}
$mode = if ($env:TYPEFIXER_SIGN_MODE -eq "store") { "store" } else { "pfx" }
$signScript = Join-Path $PSScriptRoot "sign.ps1"
& powershell.exe -NoProfile -ExecutionPolicy Bypass -File $signScript -Action sign -Mode $mode -File $FilePath
if ($LASTEXITCODE -ne 0) {
    Write-Output ("SIGN_INNO_ERROR exit=" + $LASTEXITCODE + " file=" + $FilePath)
    exit $LASTEXITCODE
}
exit 0
