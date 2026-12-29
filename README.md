<p align="center">
  <img src="assets/icon-256.png" alt="TypeFixer" width="112">
</p>

<h1 align="center">TypeFixer</h1>

<p align="center"><strong>Fix wrong keyboard-layout text, extract text with local OCR, and get more done from one lightweight Windows tray app.</strong></p>

<p align="center">
  <a href="https://github.com/PhoenixShh/TypeFixer/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/PhoenixShh/TypeFixer?style=flat-square"></a>
  <a href="https://github.com/PhoenixShh/TypeFixer/actions/workflows/ci.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/PhoenixShh/TypeFixer/ci.yml?branch=main&amp;style=flat-square"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/github/license/PhoenixShh/TypeFixer?style=flat-square"></a>
  <img alt="Platform" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-0078D4?style=flat-square">
  <img alt=".NET" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square">
  <a href="README.fa.md"><img alt="Persian README" src="https://img.shields.io/badge/README-فارسی-0f766e?style=flat-square"></a>
</p>

<p align="center">
  <img src="assets/social-preview.png" alt="TypeFixer — Persian/English text toolkit for Windows" width="100%">
</p>

TypeFixer is a bilingual **Persian/English** desktop app for **Windows 10/11 x64**, built with .NET 10 and WPF. It converts text typed with the wrong keyboard layout (`F10`), reverses text (`F6`), changes letter case (`Shift+F10`), runs local OCR (`Ctrl+Alt+O`), and adds a tray-friendly utility belt around them: snippets, QR codes, batch file conversion, encrypted backups, optional end-to-end encrypted Google sync, and optional AI assistance with your own provider key.

Everything local — text conversion, TTS, OCR, backups and batch tools — runs **on your device**, with **no telemetry**.

## ✨ Features

| | |
|---|---|
| **Layout & text tools** | F10 layout conversion (Persian ↔ English and 7 secondary languages), F6 reversal, Shift+F10 case conversion, clipboard-preserving shortcuts, current-line fallback, middle-click and double-clap triggers. |
| **Local OCR** | Tesseract 5.2.0 with 9 `tessdata_best` models + Windows OCR when installed, automatic language detection, preprocessing for dark panels and low contrast, and an optional AI extraction button. |
| **Workspace & extras** | Text workspace with live counters, QR generator, saved snippets, web search/translation, Windows SAPI read-aloud, floating indicators and language marker. |
| **Files & backup** | Batch conversion for `.txt/.md/.srt/.vtt/.csv/.log` with SRT/VTT timing preserved, plus encrypted `.tfbak` backups (password or DPAPI, compatible with older `.lnbak` files). |
| **Optional cloud** | Google sign-in (OAuth loopback + PKCE) and end-to-end encrypted sync through Firebase Firestore (PBKDF2-SHA256 + AES-256-GCM). Firebase only sees encrypted blobs. |
| **Optional AI** | Google-account AI via Firebase AI Logic, or bring your own key for Gemini, OpenAI, Groq, DeepSeek, OpenRouter, xAI, local Ollama, or a custom OpenAI-compatible provider. Long text is chunked automatically. |
| **Two themes, two languages** | Amber Night (dark) and Paper & Ink (light), full Persian RTL and English LTR interfaces, font scale 85%–130%. |
| **Secure updates** | Updates are checked from this repository's GitHub Releases; `update.json` is RSA-PSS signed, and package SHA-256 and Authenticode status are verified before install. The update window shows release notes from the signed manifest, and the optional startup notice opens it on click. |

## 📥 Download

Get the latest installers from **[GitHub Releases](https://github.com/PhoenixShh/TypeFixer/releases/latest)**:

| Asset | What it is |
|---|---|
| `TypeFixer-<version>-win64-setup.exe` | Per-user installer (Inno Setup), no administrator rights required |
| `TypeFixer-<version>-win64-portable.zip` | Single-file portable build; data stays in a `data` folder next to the exe |
| `TypeFixer-<version>-complete.zip` | Complete project archive: source, docs, mockups, previews and release packages |
| `update.json` / `update.json.sig` / `SHA256SUMS.txt` / `SIGNING.txt` | Signed update manifest, checksums and signing status |

> **Signing status:** the packages are not Authenticode-signed yet, so Windows SmartScreen may warn on first launch. The update manifest is signed and verified; every release lists exact SHA-256 hashes.

**Requirements:** Windows 10 (19041+) or Windows 11, x64. The portable build is self-contained (no .NET install needed). English and Persian UI; no account is required for local features.

## 🚀 Quick start

1. Download and run the setup, or extract the portable ZIP and run `TypeFixer.exe`.
2. Select text in any application and press **`F10`** to fix the keyboard layout, **`F6`** to reverse it, or **`Shift+F10`** to change case.
3. Press **`Ctrl+Alt+O`** and drag a screen region to open OCR. Click **Extract text**; everything stays local unless you choose an AI action.
4. Open **Settings** to change shortcuts, theme, font size, secondary language, or enable the optional startup update check.
5. Optional cloud and AI features live under **Account & sync**; nothing is sent without your consent and explicit click.

Default shortcuts: `F10` layout · `F6` reverse · `Shift+F10` case · `Ctrl+G` web search · `Ctrl+T` translate · `Ctrl+M` QR · `Alt+C` save snippet · `Alt+V` insert snippet · `Ctrl+Q` read aloud · `Ctrl+Alt+O` OCR region.

## 🖼 Screenshots

| Main (dark) | OCR | Assistant |
|---|---|---|
| ![Main](previews/main.png) | ![OCR](previews/ocr.png) | ![AI assistant](previews/ai.png) |
| **Account & sync** | **Settings** | **Batch conversion** |
| ![Account](previews/cloud.png) | ![Settings](previews/settings.png) | ![Batch](previews/batch.png) |

More screenshots — including both themes and English/Persian variants — are in [`previews/`](previews) and the design mockups are in [`mockups/`](mockups).

## 🛠 Build from source

**Prerequisites:** .NET SDK 10.0.x, PowerShell 5.1, and Inno Setup 6 for the installer. For cloud features, see [`docs/firebase.md`](docs/firebase.md); never commit `packaging/firebase.local.json` or signing keys.

```powershell
dotnet build TypeFlow.slnx -c Release --no-incremental
dotnet test tests/TypeFlow.Tests/TypeFlow.Tests.csproj -c Release --nologo
dotnet build packaging/UpdateSigner/UpdateSigner.csproj -c Release --nologo

# Portable + installer + signed update manifest (local, unsigned setup)
powershell -NoProfile -ExecutionPolicy Bypass -File packaging\build.ps1 `
  -SignMode none -RequireUpdateSignature -UpdateSignKeyFile C:\secure\update-key.txt `
  -FirebaseConfig C:\secure\firebase.local.json
```

Outputs go to `dist/` (not tracked in Git): installer, portable ZIP, `update.json`, `update.json.sig`, `SHA256SUMS.txt` and `SIGNING.txt`.

- **Step-by-step rebuild checklist:** [`docs/rebuild-from-zero.md`](docs/rebuild-from-zero.md)
- **Architecture:** [`docs/architecture.md`](docs/architecture.md)
- **Testing & evidence:** [`docs/testing.md`](docs/testing.md) · [`docs/evidence/1.10.2/`](docs/evidence/1.10.2/)
- **Firebase & AI setup:** [`docs/firebase.md`](docs/firebase.md)
- **OCR details:** [`docs/ocr.md`](docs/ocr.md)
- **Update signing:** [`docs/updates.md`](docs/updates.md) · [`docs/signing.md`](docs/signing.md)
- **Release process:** [`docs/build-and-release.md`](docs/build-and-release.md)
- **Persian documentation:** [`README.fa.md`](README.fa.md)

## 🔐 Security & privacy

- Local-first: no telemetry, no analytics, no background uploads.
- Network access happens only for: opening a browser for search/translation at your request, update checks from GitHub, and — only after explicit opt-in/consent — Google sign-in, encrypted sync, and AI requests to the provider you choose.
- API keys are stored per provider with Windows DPAPI (`ai-key-<id>.bin`); they are never sent to another provider.
- Release manifests are signed with a pinned RSA-PSS key; package hashes are verified before install.
- Please report vulnerabilities privately via **GitHub Security Advisories** — see [`SECURITY.md`](SECURITY.md). Never paste keys or personal data into issues.

## 📄 License

Original TypeFixer source code is released under the **MIT License** — see [`LICENSE`](LICENSE). Third-party components (Vazirmatn and Lalezar fonts under SIL OFL, Tesseract and `tessdata_best` under Apache-2.0, Leptonica under BSD-2-Clause, VC++ runtime) remain under their own licenses; see [`THIRD-PARTY-NOTICES.txt`](THIRD-PARTY-NOTICES.txt).

---

<p align="center"><sub>TypeFixer — made for Persian/English keyboard life on Windows.</sub></p>
