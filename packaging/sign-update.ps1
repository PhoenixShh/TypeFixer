# Signs or verifies update.json with the pinned RSA update key (RSA-PSS/SHA-256).
# Signing key: -Key <file> or the TYPEFIXER_UPDATE_SIGN_KEY environment variable (base64 PKCS#8).
# Usage:
#   powershell -NoProfile -ExecutionPolicy Bypass -File packaging\sign-update.ps1 -Action sign -Manifest dist\update.json -Signature dist\update.json.sig
#   powershell -NoProfile -ExecutionPolicy Bypass -File packaging\sign-update.ps1 -Action verify -Manifest dist\update.json -Signature dist\update.json.sig
param(
    [ValidateSet("sign", "verify")]
    [string]$Action = "sign",
    [Parameter(Mandatory = $true)][string]$Manifest,
    [Parameter(Mandatory = $true)][string]$Signature,
    [string]$Key = "",
    [string]$PublicKey = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$project = Join-Path $PSScriptRoot "UpdateSigner\UpdateSigner.csproj"
if ($Action -eq "sign") {
    $toolArgs = @("run", "--project", $project, "-c", "Release", "--", "sign", "--manifest", $Manifest, "--sig", $Signature)
    if ($Key) { $toolArgs += @("--key", $Key) }
    & dotnet @toolArgs
} else {
    if (-not $PublicKey) { $PublicKey = Join-Path $PSScriptRoot "update-public-key.txt" }
    & dotnet run --project $project -c Release -- verify --public $PublicKey --manifest $Manifest --sig $Signature
}
if ($LASTEXITCODE -ne 0) { throw "Update manifest $Action failed." }
