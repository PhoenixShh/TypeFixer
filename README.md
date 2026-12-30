<p align="center">
  <img src="assets/icon-256.png" alt="TypeFixer icon" width="108">
</p>

<h1 align="center">TypeFixer</h1>

<p align="center"><strong>Fix wrong keyboard-layout text, extract text with local OCR, and keep everyday Windows text work fast — in Persian and English.</strong></p>

<p align="center">
  <a href="https://phoenixshh.github.io/TypeFixer/"><img alt="Website" src="https://img.shields.io/badge/website-GitHub%20Pages-2bb3a3?style=flat-square"></a>
  <a href="https://github.com/PhoenixShh/TypeFixer/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/PhoenixShh/TypeFixer?style=flat-square"></a>
  <a href="https://github.com/PhoenixShh/TypeFixer/actions/workflows/ci.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/PhoenixShh/TypeFixer/ci.yml?branch=main&amp;style=flat-square"></a>
  <a href="LICENSE"><img alt="MIT license" src="https://img.shields.io/github/license/PhoenixShh/TypeFixer?style=flat-square"></a>
  <img alt="Windows 10/11 x64" src="https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-0078D4?style=flat-square">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square">
  <a href="README.fa.md"><img alt="نسخهٔ فارسی" src="https://img.shields.io/badge/README-فارسی-0f766e?style=flat-square"></a>
</p>

<p align="center">
  <a href="https://phoenixshh.github.io/TypeFixer/"><img src="assets/social-preview.png" alt="TypeFixer — Persian/English text toolkit for Windows" width="100%"></a>
</p>

TypeFixer is a bilingual **Persian/English** desktop utility for **Windows 10/11 x64**, built with **.NET 10 and WPF**. It lives in the system tray, works offline by default, and solves the small text problems that interrupt your day: wrong keyboard layout, reversed text, copy/OCR round-trips, QR codes, saved snippets and backups. Cloud sync and AI are optional and never run without your explicit action.

**Latest version:** `1.11.0` · **Website:** [phoenixshh.github.io/TypeFixer](https://phoenixshh.github.io/TypeFixer/) · **Author:** [PhoenixDev](https://github.com/PhoenixShh)

## ✨ What it does

| | |
|---|---|
| **⌨️ Layout & text** | `F10` fixes Persian ↔ English and other secondary layouts; `F6` reverses text; `Shift+F10` changes case; clipboard is restored after every operation. |
| **🔍 Local OCR** | Tesseract 5.2 with nine language models plus Windows OCR when installed, automatic language detection, preprocessing for dark panels and low contrast, and a screen-region shortcut (`Ctrl+Alt+O`). |
| **🧰 Workspace** | Text workspace with live counters, QR generator, saved snippets, web search/translation, Windows read-aloud, floating indicators and a language marker near the caret. |
| **🗂 Files & backup** | Batch conversion for `.txt/.md/.srt/.vtt/.csv/.log` with subtitle timings preserved; encrypted `.tfbak` backups (password or DPAPI). |
| **🖥 Background & tray** | Optional Windows startup runs quietly in the tray; opening TypeFixer again brings the main window forward. Operation notifications are optional (off by default). |
| **☁️ Optional cloud** | Google sign-in (OAuth loopback + PKCE) and end-to-end encrypted sync through Firebase Firestore (PBKDF2-SHA256 + AES-256-GCM). Firebase only stores encrypted data. |
| **🤖 Optional AI** | Google-account AI via Firebase AI Logic, or bring your own key for Gemini, OpenAI, Groq, DeepSeek, OpenRouter, xAI, local Ollama, or a custom OpenAI-compatible endpoint. Long text is chunked automatically. |
| **🎨 Two themes, two languages** | Amber Night (dark) and Paper & Ink (light); full Persian RTL and English LTR; font scale from 85% to 130%. |
| **🔄 Safe updates** | Checks this repository's GitHub Releases; `update.json` is RSA-PSS signed and every package is verified by size and SHA-256. Release notes appear in the update window, and the optional startup notice opens it on click. |

## 📦 Download

Get the latest build from **[GitHub Releases](https://github.com/PhoenixShh/TypeFixer/releases/latest)**:

| Package | What you get |
|---|---|
| [`TypeFixer-1.11.0-win64-setup.exe`](https://github.com/PhoenixShh/TypeFixer/releases/latest/download/TypeFixer-1.11.0-win64-setup.exe) | Per-user installer (Inno Setup), no administrator rights needed |
| [`TypeFixer-1.11.0-win64-portable.zip`](https://github.com/PhoenixShh/TypeFixer/releases/latest/download/TypeFixer-1.11.0-win64-portable.zip) | Single-file portable build; your data stays in a `data` folder next to the exe |
| `update.json` · `update.json.sig` · `SHA256SUMS.txt` · `SIGNING.txt` | Signed update manifest, checksums and signing status |

**Requirements:** Windows 10 (build 19041 or newer) or Windows 11, x64. The portable build is self-contained. No account is required for local features.

**Integrity:** packages are currently **Authenticode-unsigned**, so Windows SmartScreen may show a warning on first launch. The update manifest is signed and verified; compare the downloaded files with `SHA256SUMS.txt`:

| File | SHA-256 |
|---|---|
| `TypeFixer-1.11.0-win64-setup.exe` | `2013f8b91acc4a18c183ad543e7ef073a4ff93a6467768477dc2ad250756bb0a` |
| `TypeFixer-1.11.0-win64-portable.zip` | `3fff730f63cdfa3029ddfee7e4e80f89fff71b6cc9a123793d6be97d77fe5fc5` |

## 🚀 Quick start

1. Install TypeFixer or extract the portable ZIP and run `TypeFixer.exe`.
2. Select text in any application and press **`F10`** to fix the keyboard layout, **`F6`** to reverse it, or **`Shift+F10`** to change letter case.
3. Press **`Ctrl+Alt+O`** and drag over a screen region to open OCR; click **Extract text**. Nothing leaves your PC unless you choose an AI action.
4. Open **Settings** to adjust shortcuts, theme, font size, secondary language, or enable the optional startup update check.
5. Optional cloud and AI features are under **Account & Sync**; they only send data after you opt in and click Run.

**Default shortcuts:** `F10` layout · `F6` reverse · `Shift+F10` case · `Ctrl+G` search · `Ctrl+T` translate · `Ctrl+M` QR · `Alt+C` save snippet · `Alt+V` insert snippet · `Ctrl+Q` read aloud · `Ctrl+Alt+O` OCR region.

## 🖼 Screenshots

| Main workspace | Local OCR | AI assistant |
|---|---|---|
| ![Main window](docs/site/en/main.png) | ![OCR window](docs/site/en/ocr.png) | ![AI assistant](docs/site/en/ai.png) |
| **Account & sync** | **Settings** | **Batch conversion** |
| ![Account and sync](docs/site/en/cloud.png) | ![Settings](docs/site/en/settings.png) | ![Batch conversion](docs/site/en/batch.png) |

The bilingual landing page with an interactive language switch, download cards and gallery is on [GitHub Pages](https://phoenixshh.github.io/TypeFixer/).

## 🔐 Privacy & security

- **Local-first:** conversion, OCR, read-aloud, backups and batch tools run on your device. There is **no telemetry or analytics**.
- **No background uploads:** network access happens only when you open search/translation, check for updates, or explicitly enable optional cloud/AI features.
- **Keys stay local:** personal API keys are stored per provider in Windows DPAPI (`ai-key-<id>.bin`) and are never sent to another provider.
- **Encrypted sync:** your passphrase never leaves the device; Firebase sees only encrypted blobs and minimal metadata.
- **Verified updates:** a pinned RSA-PSS key verifies the update manifest; size and SHA-256 are checked before the installer is offered.
- **Firebase hardening:** the Cloud Function enforces App Check, the app sends `X-Firebase-AppCheck`, and Firestore rules allow only the owning user to read/write encrypted sync documents; quota documents are server-only.

Please report vulnerabilities privately through **GitHub Security Advisories** — see [`SECURITY.md`](SECURITY.md). Never put keys, tokens or personal text in a public issue. Full details: [Privacy Policy](https://phoenixshh.github.io/TypeFixer/privacy.html) · [`docs/firebase.md`](docs/firebase.md) · [`docs/limitations.md`](docs/limitations.md).

## 📚 Documentation

- **Website:** [phoenixshh.github.io/TypeFixer](https://phoenixshh.github.io/TypeFixer/)
- **Persian README:** [`README.fa.md`](README.fa.md)
- **Architecture:** [`docs/architecture.md`](docs/architecture.md)
- **OCR:** [`docs/ocr.md`](docs/ocr.md)
- **Firebase & AI setup / security:** [`docs/firebase.md`](docs/firebase.md)
- **Updates & signing:** [`docs/updates.md`](docs/updates.md) · [`docs/signing.md`](docs/signing.md)
- **Testing & evidence:** [`docs/testing.md`](docs/testing.md) · [`docs/evidence/1.11.0/`](docs/evidence/1.11.0/)
- **Limitations:** [`docs/limitations.md`](docs/limitations.md)
- **Full docs index:** [`docs/README.md`](docs/README.md)

## 📄 License

Original TypeFixer code is released under the **MIT License** — see [`LICENSE`](LICENSE). Third-party components remain under their own licenses: Vazirmatn and Lalezar fonts (SIL OFL), Tesseract and `tessdata_best` models (Apache-2.0), Leptonica (BSD-2-Clause) and the VC++ runtime. See [`THIRD-PARTY-NOTICES.txt`](THIRD-PARTY-NOTICES.txt).

---

<p align="center"><sub>Built and maintained by <a href="https://github.com/PhoenixShh">PhoenixDev</a> · TypeFixer — Persian/English text tools for Windows.</sub></p>
