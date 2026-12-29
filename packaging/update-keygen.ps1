# Generates the RSA-4096 key pair used to sign update.json.
# The private key is written only to a git-ignored local file and must be stored as the
# UPDATE_SIGNING_KEY GitHub secret. Never commit or share that file.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File packaging\update-keygen.ps1 [-Force]
param(
    [string]$PrivateKeyPath = "",
    [string]$PublicKeyPath = "",
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
if (-not $PrivateKeyPath) { $PrivateKeyPath = Join-Path $PSScriptRoot "signing.local.update-key.txt" }
if (-not $PublicKeyPath) { $PublicKeyPath = Join-Path $PSScriptRoot "update-public-key.txt" }
if ((Test-Path -LiteralPath $PrivateKeyPath) -and -not $Force) {
    throw "Private key already exists: $PrivateKeyPath. Use -Force to replace it (existing releases would no longer verify)."
}
$project = Join-Path $PSScriptRoot "UpdateSigner\UpdateSigner.csproj"
& dotnet run --project $project -c Release -- keygen --private $PrivateKeyPath --public $PublicKeyPath
if ($LASTEXITCODE -ne 0) { throw "Update key generation failed." }
Write-Host "Public key: $PublicKeyPath"
Write-Host "Private key: $PrivateKeyPath (git-ignored; store its contents as UPDATE_SIGNING_KEY secret)"
