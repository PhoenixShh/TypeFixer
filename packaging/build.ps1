# TypeFixer build pipeline: tests -> portable publish -> optional Authenticode signing -> ZIP -> Inno Setup -> signatures/hashes.
# Usage: powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1
# Signing:
#   -SignMode auto|none|pfx|store|self-signed   (auto uses env vars when present, else unsigned)
#   -RequireSignature                           (fail unless signature verification succeeds)
#   -OutputRoot <dir>                           (default: dist; use work\sign-test for self-signed tests)
# Environment (never commit secrets):
#   pfx:   TYPEFIXER_SIGN_PFX, TYPEFIXER_SIGN_PFX_PASSWORD
#   store: TYPEFIXER_SIGN_THUMBPRINT
#   url:   TYPEFIXER_SIGN_TIMESTAMP_URL (default http://timestamp.digicert.com)
#   update manifest key: TYPEFIXER_UPDATE_SIGN_KEY (base64 PKCS#8) or -UpdateSignKeyFile
#   firebase client config (public ids only): packaging\firebase.local.json or -FirebaseConfig,
#     or TYPEFIXER_FIREBASE_PROJECT_ID / _API_KEY / _GOOGLE_CLIENT_ID / _GOOGLE_CLIENT_SECRET /
#     _FUNCTIONS_REGION / _FUNCTIONS_URL
param(
    [ValidateSet("auto", "none", "pfx", "store", "self-signed")]
    [string]$SignMode = "auto",
    [switch]$RequireSignature,
    [string]$OutputRoot = "dist",
    [string]$TimestampUrl = "",
    [switch]$NoTimestamp,
    [string]$UpdateRepository = "",
    [string]$UpdateSignKeyFile = "",
    [switch]$RequireUpdateSignature,
    [string]$ReleaseNotes = "",
    [string]$ReleaseNotesFile = "",
    [string]$FirebaseConfig = "",
    [switch]$RequireFirebase
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$version = "1.11.0"
if (-not $ReleaseNotes -and $ReleaseNotesFile) {
    $notesPath = if ([System.IO.Path]::IsPathRooted($ReleaseNotesFile)) { $ReleaseNotesFile } else { Join-Path $root $ReleaseNotesFile }
    if (-not (Test-Path -LiteralPath $notesPath)) { throw "Release notes file not found: $notesPath" }
    $ReleaseNotes = (Get-Content -LiteralPath $notesPath -Raw -Encoding UTF8).Trim()
}
$outRoot = if ([System.IO.Path]::IsPathRooted($OutputRoot)) { $OutputRoot } else { Join-Path $root $OutputRoot }
$portableName = "TypeFixer-$version-win64-portable"
$portableDir = Join-Path $outRoot "portable\$portableName"
$zipPath = Join-Path $outRoot "portable\$portableName.zip"
$setupPath = Join-Path $outRoot "installer\TypeFixer-$version-win64-setup.exe"
$updateManifestPath = Join-Path $outRoot "update.json"
$updateSignaturePath = Join-Path $outRoot "update.json.sig"
$updateSignerProject = Join-Path $root "packaging\UpdateSigner\UpdateSigner.csproj"
$signScript = Join-Path $root "packaging\sign.ps1"
$innoSignScript = Join-Path $root "packaging\sign-inno.ps1"
$updateSignScript = Join-Path $root "packaging\sign-update.ps1"
$signExe = Join-Path $env:SystemRoot "System32\WindowsPowerShell\v1.0\powershell.exe"
if (-not $UpdateRepository) {
    if ($env:GITHUB_REPOSITORY) { $UpdateRepository = $env:GITHUB_REPOSITORY }
    elseif ($env:TYPEFIXER_UPDATE_REPO) { $UpdateRepository = $env:TYPEFIXER_UPDATE_REPO }
    else { $UpdateRepository = "PhoenixShh/TypeFixer" }
}

# Firebase client configuration: public identifiers embedded at build time.
# Never put Gemini API keys or Service Account JSON in this file.
$fbConfig = @{
    ProjectId = ""
    ApiKey = ""
    GoogleClientId = ""
    GoogleClientSecret = ""
    FunctionsRegion = ""
    FunctionsUrl = ""
    FunctionsDeployed = ""
    AppCheckAppId = ""
    AppCheckDebugToken = ""
}
$fbConfigPath = ""
if ($FirebaseConfig) { $fbConfigPath = $FirebaseConfig }
elseif (Test-Path -LiteralPath "packaging\firebase.local.json") { $fbConfigPath = "packaging\firebase.local.json" }
if ($fbConfigPath) {
    if (-not (Test-Path -LiteralPath $fbConfigPath)) { throw "Firebase config file not found: $fbConfigPath" }
    $fbJson = Get-Content -LiteralPath $fbConfigPath -Raw | ConvertFrom-Json
    foreach ($name in @("projectId", "apiKey", "googleClientId", "googleClientSecret", "functionsRegion", "functionsUrl", "functionsDeployed", "appCheckAppId", "appCheckDebugToken")) {
        if ($fbJson.PSObject.Properties.Name -contains $name -and $fbJson.$name) {
            switch ($name) {
                "projectId" { $fbConfig.ProjectId = [string]$fbJson.$name }
                "apiKey" { $fbConfig.ApiKey = [string]$fbJson.$name }
                "googleClientId" { $fbConfig.GoogleClientId = [string]$fbJson.$name }
                "googleClientSecret" { $fbConfig.GoogleClientSecret = [string]$fbJson.$name }
                "functionsRegion" { $fbConfig.FunctionsRegion = [string]$fbJson.$name }
                "functionsUrl" { $fbConfig.FunctionsUrl = [string]$fbJson.$name }
                "functionsDeployed" {
                    if ($fbJson.$name -eq $true -or [string]$fbJson.$name -eq "true") { $fbConfig.FunctionsDeployed = "true" }
                    else { $fbConfig.FunctionsDeployed = "false" }
                }
                "appCheckAppId" { $fbConfig.AppCheckAppId = [string]$fbJson.$name }
                "appCheckDebugToken" { $fbConfig.AppCheckDebugToken = [string]$fbJson.$name }
            }
        }
    }
}
if ($env:TYPEFIXER_FIREBASE_PROJECT_ID) { $fbConfig.ProjectId = $env:TYPEFIXER_FIREBASE_PROJECT_ID }
if ($env:TYPEFIXER_FIREBASE_API_KEY) { $fbConfig.ApiKey = $env:TYPEFIXER_FIREBASE_API_KEY }
if ($env:TYPEFIXER_FIREBASE_GOOGLE_CLIENT_ID) { $fbConfig.GoogleClientId = $env:TYPEFIXER_FIREBASE_GOOGLE_CLIENT_ID }
if ($env:TYPEFIXER_FIREBASE_GOOGLE_CLIENT_SECRET) { $fbConfig.GoogleClientSecret = $env:TYPEFIXER_FIREBASE_GOOGLE_CLIENT_SECRET }
if ($env:TYPEFIXER_FIREBASE_FUNCTIONS_REGION) { $fbConfig.FunctionsRegion = $env:TYPEFIXER_FIREBASE_FUNCTIONS_REGION }
if ($env:TYPEFIXER_FIREBASE_FUNCTIONS_URL) { $fbConfig.FunctionsUrl = $env:TYPEFIXER_FIREBASE_FUNCTIONS_URL }
if ($env:TYPEFIXER_FIREBASE_FUNCTIONS_DEPLOYED) {
    if ($env:TYPEFIXER_FIREBASE_FUNCTIONS_DEPLOYED -eq "true") { $fbConfig.FunctionsDeployed = "true" }
    else { $fbConfig.FunctionsDeployed = "false" }
}
if ($env:TYPEFIXER_FIREBASE_APPCHECK_APP_ID) { $fbConfig.AppCheckAppId = $env:TYPEFIXER_FIREBASE_APPCHECK_APP_ID }
if ($env:TYPEFIXER_FIREBASE_APPCHECK_DEBUG_TOKEN) { $fbConfig.AppCheckDebugToken = $env:TYPEFIXER_FIREBASE_APPCHECK_DEBUG_TOKEN }
$firebaseSignInReady = [bool]$fbConfig.ProjectId -and [bool]$fbConfig.ApiKey -and [bool]$fbConfig.GoogleClientId
$firebaseAppCheckReady = $firebaseSignInReady -and [bool]$fbConfig.AppCheckAppId -and [bool]$fbConfig.AppCheckDebugToken
Write-Host ("Firebase config presence: sign-in=" + $firebaseSignInReady + " clientSecret=" + [bool]$fbConfig.GoogleClientSecret + " appCheck=" + $firebaseAppCheckReady + " functionsDeployed=" + ($fbConfig.FunctionsDeployed -eq "true"))
if ($RequireFirebase -and -not $firebaseSignInReady) {
    throw "Firebase sign-in configuration is incomplete (projectId, apiKey and googleClientId are required). Provide -FirebaseConfig or the TYPEFIXER_FIREBASE_* variables."
}
$firebaseProps = @(
    ("-p:FirebaseProjectId=" + $fbConfig.ProjectId),
    ("-p:FirebaseApiKey=" + $fbConfig.ApiKey),
    ("-p:FirebaseGoogleClientId=" + $fbConfig.GoogleClientId),
    ("-p:FirebaseFunctionsRegion=" + $fbConfig.FunctionsRegion),
    ("-p:FirebaseFunctionsUrl=" + $fbConfig.FunctionsUrl),
    ("-p:FirebaseFunctionsDeployed=" + $fbConfig.FunctionsDeployed),
    ("-p:FirebaseAppCheckAppId=" + $fbConfig.AppCheckAppId),
    ("-p:FirebaseAppCheckDebugToken=" + $fbConfig.AppCheckDebugToken)
)
Write-Host ("Firebase project: " + $(if ($fbConfig.ProjectId) { $fbConfig.ProjectId } else { "(not configured)" }) + $(if ($fbConfig.FunctionsDeployed -eq "true") { " (cloud AI function deployed)" } else { " (cloud AI function not deployed)" }) + $(if ($fbConfig.AppCheckDebugToken) { " (App Check debug token configured)" } else { "" }))

# Resolve effective signing mode without printing or persisting any secrets.
$effectiveMode = $SignMode
if ($SignMode -eq "auto") {
    if ($env:TYPEFIXER_SIGN_PFX) { $effectiveMode = "pfx" }
    elseif ($env:TYPEFIXER_SIGN_THUMBPRINT) { $effectiveMode = "store" }
    else { $effectiveMode = "none" }
}
if (-not $TimestampUrl -and $env:TYPEFIXER_SIGN_TIMESTAMP_URL) { $TimestampUrl = $env:TYPEFIXER_SIGN_TIMESTAMP_URL }
if (-not $TimestampUrl) { $TimestampUrl = "http://timestamp.digicert.com" }
$signingEnabled = ($effectiveMode -ne "none")
if ($RequireSignature -and -not $signingEnabled) {
    throw "RequireSignature was set but no signing configuration is available. Set TYPEFIXER_SIGN_PFX (+password) or TYPEFIXER_SIGN_THUMBPRINT, or pass -SignMode pfx|store."
}

$envNames = @("TYPEFIXER_SIGN_MODE", "TYPEFIXER_SIGN_PFX", "TYPEFIXER_SIGN_PFX_PASSWORD", "TYPEFIXER_SIGN_THUMBPRINT", "TYPEFIXER_SIGN_TIMESTAMP_URL", "TYPEFIXER_SIGN_NO_TIMESTAMP", "FirebaseGoogleClientSecret", "TYPEFIXER_FIREBASE_APPCHECK_DEBUG_TOKEN")
$savedEnv = @{}
foreach ($name in $envNames) { $savedEnv[$name] = [Environment]::GetEnvironmentVariable($name, "Process") }
$testPfxPath = $null
$innoTempDir = $null

function Invoke-SignHelper {
    param([string[]]$Arguments)
    & $signExe -NoProfile -ExecutionPolicy Bypass -File $signScript @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Signing helper failed with exit code $LASTEXITCODE." }
}

try {
    if ($signingEnabled) {
        Write-Host ("Signing enabled: mode=" + $effectiveMode)
        if ($effectiveMode -eq "self-signed") {
            $testPfxPath = Join-Path $outRoot "signing-test.pfx"
            $testPassword = "TypeFixerTest-" + [Guid]::NewGuid().ToString("N")
            Invoke-SignHelper @("-Action", "create-test-cert", "-PfxPath", $testPfxPath, "-PfxPassword", $testPassword)
            if (-not (Test-Path -LiteralPath $testPfxPath)) { throw "Failed to create self-signed test certificate." }
            $env:TYPEFIXER_SIGN_MODE = "pfx"
            $env:TYPEFIXER_SIGN_PFX = $testPfxPath
            $env:TYPEFIXER_SIGN_PFX_PASSWORD = $testPassword
            $env:TYPEFIXER_SIGN_NO_TIMESTAMP = "1"
            $NoTimestamp = $true
        }
        elseif ($effectiveMode -eq "pfx") {
            if (-not $env:TYPEFIXER_SIGN_PFX) { throw "SignMode pfx requires TYPEFIXER_SIGN_PFX." }
            if (-not (Test-Path -LiteralPath $env:TYPEFIXER_SIGN_PFX)) { throw "PFX file not found: $($env:TYPEFIXER_SIGN_PFX)" }
            if ($null -eq $env:TYPEFIXER_SIGN_PFX_PASSWORD) { throw "SignMode pfx requires TYPEFIXER_SIGN_PFX_PASSWORD." }
            $env:TYPEFIXER_SIGN_MODE = "pfx"
            $env:TYPEFIXER_SIGN_TIMESTAMP_URL = $TimestampUrl
            if ($NoTimestamp) { $env:TYPEFIXER_SIGN_NO_TIMESTAMP = "1" } else { Remove-Item Env:TYPEFIXER_SIGN_NO_TIMESTAMP -ErrorAction SilentlyContinue }
        }
        elseif ($effectiveMode -eq "store") {
            if (-not $env:TYPEFIXER_SIGN_THUMBPRINT) { throw "SignMode store requires TYPEFIXER_SIGN_THUMBPRINT." }
            $env:TYPEFIXER_SIGN_MODE = "store"
            $env:TYPEFIXER_SIGN_TIMESTAMP_URL = $TimestampUrl
            if ($NoTimestamp) { $env:TYPEFIXER_SIGN_NO_TIMESTAMP = "1" } else { Remove-Item Env:TYPEFIXER_SIGN_NO_TIMESTAMP -ErrorAction SilentlyContinue }
        }
    }
    else {
        Write-Warning "No signing configuration found: building UNSIGNED packages (not suitable for a trusted public release)."
        if ($RequireSignature) { throw "RequireSignature was set but signing is disabled." }
    }

    Write-Host "[1/5] Running tests..."
    dotnet test "tests\TypeFlow.Tests\TypeFlow.Tests.csproj" -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }

    Write-Host "[2/5] Publishing portable build..."
    # Pass the OAuth desktop client secret to MSBuild through the environment (not the command line/logs).
    if ($fbConfig.GoogleClientSecret) { $env:FirebaseGoogleClientSecret = $fbConfig.GoogleClientSecret }
    else { Remove-Item Env:FirebaseGoogleClientSecret -ErrorAction SilentlyContinue }
    if (Test-Path $portableDir) { Remove-Item $portableDir -Recurse -Force }
    New-Item -ItemType Directory -Path $portableDir -Force | Out-Null
    dotnet publish "src\TypeFlow.App\TypeFlow.App.csproj" -c Release -r win-x64 --self-contained true `
      -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
      -p:UpdateRepository=$UpdateRepository `
      @firebaseProps `
      -p:DebugType=None -p:DebugSymbols=false -o $portableDir --nologo
    if ($LASTEXITCODE -ne 0) { throw "Publish failed." }
    $portableExe = Join-Path $portableDir "TypeFixer.exe"
    if ($signingEnabled) {
        Write-Host "[2b/5] Signing portable executable..."
        $signArgs = @("-Action", "sign", "-Mode", $env:TYPEFIXER_SIGN_MODE, "-File", $portableExe, "-TimestampUrl", $TimestampUrl)
        if ($NoTimestamp) { $signArgs += "-NoTimestamp" }
        Invoke-SignHelper $signArgs
    }
    Copy-Item "packaging\README-PORTABLE.txt" (Join-Path $portableDir "README-PORTABLE.txt") -Force
    Copy-Item "THIRD-PARTY-NOTICES.txt" (Join-Path $portableDir "THIRD-PARTY-NOTICES.txt") -Force
    # Native Tesseract libraries and language models are embedded resources extracted at runtime.
    foreach ($extraNative in @("x64", "x86")) {
        $extraPath = Join-Path $portableDir $extraNative
        if (Test-Path -LiteralPath $extraPath) { Remove-Item -LiteralPath $extraPath -Recurse -Force }
    }
    New-Item -ItemType File -Path (Join-Path $portableDir "TypeFixer.portable") -Force | Out-Null
    $dataDir = Join-Path $portableDir "data"
    if (Test-Path $dataDir) { Remove-Item $dataDir -Recurse -Force }

    Write-Host "[3/5] Creating portable ZIP..."
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory($portableDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $true)

    Write-Host "[4/5] Compiling Inno Setup installer..."
    $iscc = @(
      (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
      "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
      "C:\Program Files\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) {
      $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
      if ($cmd) { $iscc = $cmd.Source }
    }
    if (-not $iscc) { throw "ISCC.exe not found. Install Inno Setup 6 first (winget install JRSoftware.InnoSetup)." }
    $isccArgs = @("/DAppVersion=$version", ("/DPortableExe=" + $portableExe), ("/O" + (Join-Path $outRoot "installer")))
    if ($signingEnabled) {
        # Inno Setup passes $f (quoted) to the sign command and runs it from its own working
        # directory. Put the wrapper in a space-free temp folder so the command needs no quotes.
        $innoTempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("typefixer-sign-" + [Guid]::NewGuid().ToString("N"))
        New-Item -ItemType Directory -Path $innoTempDir -Force | Out-Null
        Copy-Item -LiteralPath $signScript -Destination (Join-Path $innoTempDir "sign.ps1") -Force
        $innoSignWrapper = Join-Path $innoTempDir "sign-inno.ps1"
        Copy-Item -LiteralPath $innoSignScript -Destination $innoSignWrapper -Force
        if ($innoSignWrapper -match '\s') { throw "Temporary signing path contains spaces: $innoSignWrapper" }
        $signCmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File $innoSignWrapper `$f"
        $isccArgs += "/DSignEnabled=1"
        $isccArgs += ("/Stypesign=" + $signCmd)
    }
    $isccArgs += "packaging\inno\TypeFixer.iss"
    & $iscc @isccArgs
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compile failed." }

    Write-Host "[4b/5] Generating and signing update manifest..."
    if (-not (Test-Path -LiteralPath $setupPath)) { throw "Setup executable missing after compile: $setupPath" }
    $manifestArgs = @("run", "--project", $updateSignerProject, "-c", "Release", "--", "manifest",
        "--version", $version, "--repo", $UpdateRepository,
        "--installer", $setupPath, "--portable", $zipPath,
        "--out", $updateManifestPath)
    if ($ReleaseNotes) { $manifestArgs += @("--notes", $ReleaseNotes) }
    & dotnet @manifestArgs
    if ($LASTEXITCODE -ne 0) { throw "Update manifest generation failed." }

    $updateKeyFile = $UpdateSignKeyFile
    if (-not $updateKeyFile -and -not $env:TYPEFIXER_UPDATE_SIGN_KEY) {
        $candidateKey = Join-Path $root "packaging\signing.local.update-key.txt"
        if (Test-Path -LiteralPath $candidateKey) { $updateKeyFile = $candidateKey }
    }
    $hasUpdateKey = [bool]($env:TYPEFIXER_UPDATE_SIGN_KEY -or ($updateKeyFile -and (Test-Path -LiteralPath $updateKeyFile)))
    if (-not $hasUpdateKey -and $RequireUpdateSignature) {
        throw "RequireUpdateSignature was set but no update signing key is available. Set TYPEFIXER_UPDATE_SIGN_KEY or pass -UpdateSignKeyFile."
    }
    if ($hasUpdateKey) {
        $updateSignArgs = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", $updateSignScript,
            "-Action", "sign", "-Manifest", $updateManifestPath, "-Signature", $updateSignaturePath)
        if (-not $env:TYPEFIXER_UPDATE_SIGN_KEY -and $updateKeyFile) { $updateSignArgs += @("-Key", $updateKeyFile) }
        & $signExe @updateSignArgs
        if ($LASTEXITCODE -ne 0) { throw "Update manifest signing failed." }
        & $signExe -NoProfile -ExecutionPolicy Bypass -File $updateSignScript -Action verify `
            -Manifest $updateManifestPath -Signature $updateSignaturePath
        if ($LASTEXITCODE -ne 0) { throw "Update manifest verification failed." }
    } else {
        Write-Warning "No update signing key found: update.json is UNSIGNED and must not be published."
        if (Test-Path -LiteralPath $updateSignaturePath) { Remove-Item -LiteralPath $updateSignaturePath -Force }
    }

    Write-Host "[5/5] Verifying signatures and writing hashes..."
    if ($signingEnabled) {
        if (-not (Test-Path -LiteralPath $setupPath)) { throw "Setup executable missing after compile: $setupPath" }
        foreach ($verifyFile in @($portableExe, $setupPath)) {
            $verifyArgs = @("-Action", "verify", "-File", $verifyFile)
            if ($effectiveMode -eq "self-signed") { $verifyArgs += "-AllowSelfSigned" } else { $verifyArgs += "-RequireTrusted" }
            Invoke-SignHelper $verifyArgs
        }
    }

    $files = @($zipPath, $setupPath, $updateManifestPath)
    if (Test-Path -LiteralPath $updateSignaturePath) { $files += $updateSignaturePath }
    $lines = foreach ($f in $files) {
        $hash = (Get-FileHash -Algorithm SHA256 -Path $f).Hash.ToLowerInvariant()
        "$hash  $([System.IO.Path]::GetFileName($f))"
    }
    $lines | Set-Content -Path (Join-Path $outRoot "SHA256SUMS.txt") -Encoding ASCII

    $signingLines = New-Object System.Collections.Generic.List[string]
    $signingLines.Add("VERSION=$version")
    $signingLines.Add("SIGNING_MODE=$effectiveMode")
    $signingLines.Add("UPDATE_REPOSITORY=$UpdateRepository")
    $signingLines.Add("UPDATE_MANIFEST_SIGNATURE=$(if ($hasUpdateKey) { 'SIGNED' } else { 'UNSIGNED' })")
    $signingLines.Add("UPDATE_MANIFEST_SHA256=$((Get-FileHash -Algorithm SHA256 -Path $updateManifestPath).Hash.ToLowerInvariant())")
    if ($hasUpdateKey) {
        $signingLines.Add("UPDATE_MANIFEST_SIG_SHA256=$((Get-FileHash -Algorithm SHA256 -Path $updateSignaturePath).Hash.ToLowerInvariant())")
    }
    if ($signingEnabled) {
        $signingLines.Add("SIGNING_REQUIRED=$([bool]$RequireSignature)")
        if ($effectiveMode -eq "self-signed") {
            $signingLines.Add("NOTE=SELF-SIGNED TEST CERTIFICATE - NOT TRUSTED BY WINDOWS; DO NOT PUBLISH AS A TRUSTED RELEASE.")
        } else {
            $signingLines.Add("TIMESTAMP_URL=$TimestampUrl")
        }
        foreach ($f in @($portableExe, $setupPath)) {
            $sig = Get-AuthenticodeSignature -FilePath $f
            $subject = if ($sig.SignerCertificate) { $sig.SignerCertificate.Subject } else { "" }
            $thumb = if ($sig.SignerCertificate) { $sig.SignerCertificate.Thumbprint } else { "" }
            $ts = if ($sig.TimeStamperCertificate) { $sig.TimeStamperCertificate.Subject } else { "" }
            $sha = (Get-FileHash -Algorithm SHA256 -Path $f).Hash.ToLowerInvariant()
            $signingLines.Add("FILE=$([System.IO.Path]::GetFileName($f)) STATUS=$($sig.Status) SUBJECT=$subject THUMBPRINT=$thumb TIMESTAMP=$ts SHA256=$sha")
        }
    } else {
        $signingLines.Add("SIGNING_REQUIRED=False")
        $signingLines.Add("NOTE=UNSIGNED BUILD - not suitable for a trusted public release.")
        foreach ($f in @($portableExe, $setupPath)) {
            $sha = (Get-FileHash -Algorithm SHA256 -Path $f).Hash.ToLowerInvariant()
            $signingLines.Add("FILE=$([System.IO.Path]::GetFileName($f)) STATUS=NotSigned SHA256=$sha")
        }
    }
    $signingLines | Set-Content -Path (Join-Path $outRoot "SIGNING.txt") -Encoding UTF8

    Write-Host "Done."
    $lines
}
finally {
    if ($testPfxPath -and (Test-Path -LiteralPath $testPfxPath)) {
        Remove-Item -LiteralPath $testPfxPath -Force -ErrorAction SilentlyContinue
    }
    if ($innoTempDir -and (Test-Path -LiteralPath $innoTempDir)) {
        Remove-Item -LiteralPath $innoTempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
    foreach ($name in $envNames) {
        [Environment]::SetEnvironmentVariable($name, $savedEnv[$name], "Process")
    }
}
