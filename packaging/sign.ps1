# TypeFixer Authenticode signing helper (Windows PowerShell 5.1+).
# Uses built-in Set-AuthenticodeSignature/Get-AuthenticodeSignature so no Windows SDK/signtool is required.
param(
    [ValidateSet("sign", "verify", "create-test-cert")]
    [string]$Action = "sign",
    [ValidateSet("pfx", "store")]
    [string]$Mode = "pfx",
    [string[]]$Files = @(),
    [string]$File,
    [string]$PfxPath,
    [string]$PfxPassword,
    [string]$Thumbprint,
    [string]$TimestampUrl,
    [switch]$NoTimestamp,
    [switch]$AllowSelfSigned,
    [switch]$RequireTrusted
)

$ErrorActionPreference = "Stop"
if ($File) { $Files = @($Files) + $File }
if (-not $TimestampUrl) { $TimestampUrl = $env:TYPEFIXER_SIGN_TIMESTAMP_URL }
if (-not $TimestampUrl) { $TimestampUrl = "http://timestamp.digicert.com" }
if (-not $NoTimestamp -and $env:TYPEFIXER_SIGN_NO_TIMESTAMP -eq "1") { $NoTimestamp = $true }
if (-not $PfxPath) { $PfxPath = $env:TYPEFIXER_SIGN_PFX }
if (-not $PfxPassword) { $PfxPassword = $env:TYPEFIXER_SIGN_PFX_PASSWORD }
if (-not $Thumbprint) { $Thumbprint = $env:TYPEFIXER_SIGN_THUMBPRINT }

function Format-Thumbprint([string]$value) {
    return ($value -replace '[^0-9A-Fa-f]', '').ToUpperInvariant()
}

function Test-HasSignature($sig) {
    if ($null -eq $sig) { return $false }
    if ($null -eq $sig.SignerCertificate) { return $false }
    $status = [string]$sig.Status
    return ($status -ne "NotSigned" -and $status -ne "HashMismatch" -and $status -ne "NotSupportedFileFormat")
}

function Get-CodeSigningCertificate {
    $flags = [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet -bor
             [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable
    if ($Mode -eq "pfx") {
        if (-not $PfxPath -or -not (Test-Path -LiteralPath $PfxPath)) {
            throw "PFX certificate not found. Set TYPEFIXER_SIGN_PFX or pass -PfxPath."
        }
        if ($null -eq $PfxPassword) { throw "PFX password is missing. Set TYPEFIXER_SIGN_PFX_PASSWORD." }
        $cert = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($PfxPath, $PfxPassword, $flags)
    } else {
        if (-not $Thumbprint) { throw "Certificate thumbprint is missing. Set TYPEFIXER_SIGN_THUMBPRINT." }
        $clean = Format-Thumbprint $Thumbprint
        $cert = Get-Item -LiteralPath ("Cert:\CurrentUser\My\" + $clean)
    }
    if (-not $cert.HasPrivateKey) {
        throw "Certificate '$($cert.Subject)' has no accessible private key (hardware token/PIN or permissions?)."
    }
    $hasCodeSigningEku = $false
    foreach ($ext in $cert.Extensions) {
        if ($ext.Oid -and $ext.Oid.Value -eq "2.5.29.37") {
            $eku = [System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension]$ext
            foreach ($oid in $eku.EnhancedKeyUsages) {
                if ($oid.Value -eq "1.3.6.1.5.5.7.3.3") { $hasCodeSigningEku = $true }
            }
        }
    }
    if (-not $hasCodeSigningEku) {
        Write-Warning "Certificate '$($cert.Subject)' has no Code Signing EKU (1.3.6.1.5.5.7.3.3); signing may not be trusted by Windows."
    }
    return $cert
}

function Invoke-SignFile([string]$Path, $Cert) {
    if (-not (Test-Path -LiteralPath $Path)) { throw "File to sign not found: $Path" }
    $params = @{
        FilePath = $Path
        Certificate = $Cert
        HashAlgorithm = "SHA256"
    }
    if (-not $NoTimestamp -and $TimestampUrl) { $params["TimestampServer"] = $TimestampUrl }
    $sig = Set-AuthenticodeSignature @params
    if (-not (Test-HasSignature $sig)) {
        throw "Signing failed for '$Path': $($sig.Status) - $($sig.StatusMessage)"
    }
    return $sig
}

function Write-SignatureSummary([string]$Path, $sig, [bool]$RequireTrustedResult) {
    $subject = if ($sig.SignerCertificate) { $sig.SignerCertificate.Subject } else { "" }
    $thumb = if ($sig.SignerCertificate) { $sig.SignerCertificate.Thumbprint } else { "" }
    $ts = if ($sig.TimeStamperCertificate) { $sig.TimeStamperCertificate.Subject } else { "" }
    Write-Output ("SIGNED file=" + $Path + " status=" + $sig.Status + " subject=" + $subject + " thumbprint=" + $thumb + " timestamp=" + $(if ($ts) { "yes" } else { "no" }))
}

function New-TestCodeSigningPfx([string]$OutPath, [string]$Password) {
    if (-not $OutPath) { throw "Output PFX path is required." }
    if (-not $Password) { throw "Test PFX password is required." }
    Import-Module PKI -ErrorAction Stop
    $dir = Split-Path -Parent $OutPath
    if ($dir -and -not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
    if (Test-Path -LiteralPath $OutPath) { Remove-Item -LiteralPath $OutPath -Force }
    $secure = ConvertTo-SecureString -String $Password -AsPlainText -Force
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject "CN=TypeFixer Test Signing" `
        -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 -KeyUsage DigitalSignature `
        -KeyExportPolicy Exportable -CertStoreLocation "Cert:\CurrentUser\My" `
        -NotBefore (Get-Date).AddDays(-1) -NotAfter (Get-Date).AddDays(7)
    try {
        Export-PfxCertificate -Cert $cert -FilePath $OutPath -Password $secure | Out-Null
    }
    finally {
        # Do not leave the ephemeral test certificate in the user's certificate store.
        Remove-Item -LiteralPath ("Cert:\CurrentUser\My\" + $cert.Thumbprint) -Force -ErrorAction SilentlyContinue
    }
    Write-Output ("TEST_CERT_CREATED pfx=" + $OutPath + " subject=" + $cert.Subject + " thumbprint=" + $cert.Thumbprint)
}

try {
    switch ($Action) {
        "create-test-cert" {
            New-TestCodeSigningPfx -OutPath $PfxPath -Password $PfxPassword
            exit 0
        }
        "sign" {
            if (-not $Files -or $Files.Count -eq 0) { throw "No files specified for signing." }
            $cert = Get-CodeSigningCertificate
            $failed = 0
            foreach ($f in $Files) {
                try {
                    $sig = Invoke-SignFile -Path $f -Cert $cert
                    Write-SignatureSummary -Path $f -sig $sig -RequireTrustedResult:$false
                }
                catch {
                    $failed++
                    Write-Output ("SIGN_FAILED file=" + $f + " error=" + $_.Exception.Message)
                }
            }
            if ($cert -and $cert.Thumbprint) {
                Write-Output ("SIGN_CERT subject=" + $cert.Subject + " thumbprint=" + $cert.Thumbprint + " mode=" + $Mode)
            }
            if ($failed -gt 0) { exit 1 }
            exit 0
        }
        "verify" {
            if (-not $Files -or $Files.Count -eq 0) { throw "No files specified for verification." }
            $failed = 0
            foreach ($f in $Files) {
                if (-not (Test-Path -LiteralPath $f)) {
                    Write-Output ("VERIFY_FAILED file=" + $f + " error=missing")
                    $failed++
                    continue
                }
                $sig = Get-AuthenticodeSignature -FilePath $f
                $hasSig = Test-HasSignature $sig
                $isTrusted = ((Test-HasSignature $sig) -and ([string]$sig.Status -eq "Valid"))
                $hasTimestamp = ($null -ne $sig.TimeStamperCertificate)
                $ok = if ($AllowSelfSigned) { $hasSig } elseif ($RequireTrusted -or -not $AllowSelfSigned) { $isTrusted -and $hasTimestamp } else { $hasSig }
                $subject = if ($sig.SignerCertificate) { $sig.SignerCertificate.Subject } else { "" }
                $thumb = if ($sig.SignerCertificate) { $sig.SignerCertificate.Thumbprint } else { "" }
                if ($ok) {
                    Write-Output ("VERIFY_OK file=" + $f + " status=" + $sig.Status + " trusted=" + $isTrusted + " timestamp=" + $hasTimestamp + " subject=" + $subject + " thumbprint=" + $thumb)
                } else {
                    $failed++
                    Write-Output ("VERIFY_FAILED file=" + $f + " status=" + $sig.Status + " trusted=" + $isTrusted + " timestamp=" + $hasTimestamp + " message=" + $sig.StatusMessage)
                }
            }
            if ($failed -gt 0) { exit 1 }
            exit 0
        }
    }
}
catch {
    Write-Output ("SIGN_ERROR " + $_.Exception.Message)
    exit 1
}
