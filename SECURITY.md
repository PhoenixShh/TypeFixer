# Security Policy

## Supported versions

| Version | Supported |
|---|---|
| 1.11.x | Yes |
| 1.10.x | Security fixes only |

## Reporting a vulnerability

Please report security issues privately through **GitHub Security Advisories**
(the repository's Security tab -> "Report a vulnerability"). Do not open a
public issue for an unpatched vulnerability.

Include the affected version, steps to reproduce, impact, and any relevant
logs with secrets removed. Do **not** include API keys, OAuth tokens, Firebase
configuration values, signing keys, passphrases, or personal text.

## Scope

In scope: the desktop application (source in `src/`), the Firebase Cloud
Function (`firebase/functions/`), update-manifest verification, credential
storage, encrypted backup/sync, and release/packaging scripts.

Out of scope: vulnerabilities in third-party services (Google/Firebase, AI
providers, Ollama, Tesseract), issues requiring a compromised local machine or
a malicious local administrator, and social engineering.

## Secret handling

Build-time configuration (`packaging/firebase.local.json`), signing private
keys (`packaging/signing.local.*`), `firebase/.firebaserc`, and local GitHub
token files (`.gh-token*`) are local and must never be committed. The
repository publishes no application secrets. The App Check debug token,
Firebase web API key, and desktop OAuth client secret used by configured
builds are client-side identifiers embedded in the built app, not server
credentials; the update signing private key remains private.
