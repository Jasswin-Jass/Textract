<p align="center">
  <img src="src/Textract.App/Assets/textract.png" alt="Textract logo" width="88" />
</p>

<h1 align="center">Textract</h1>

<p align="center">
  A lightweight, offline Windows 10/11 utility to select an area on screen and copy the text inside it in its exact original format.
</p>

---

## Features

- **Area-first capture** — Press `Ctrl + Alt + Space`, drag a rectangle over the exact region you want (video, slide, image, app), and OCR runs *only* inside that box so surrounding text never leaks in.
- **Direct text selection** — Click and drag across specific words/lines inside the selected box (double-click word, triple-click line, `Ctrl + Drag` multi-select, `Ctrl + A` all), or click **Copy all**.
- **Exact format preservation** — Single unified formatter keeps leading indentation, line breaks, blank lines, internal spacing, brackets, quotes, and operators intact for both code and regular text/letters.
- **Offline `PP-OCRv5` engine** — Bundled via `RapidOcrNet` (~13 MB ONNX models). Works with no internet connection and no Windows OCR language packs required.
- **Privacy by default** — Screen frames stay strictly in RAM during capture and are cleared immediately on close. Zero saved screenshots.
- **Tray-ready & customizable** — Double-clicking the shortcut while running opens the compact Settings window instead of showing an error popup.

## Quick Start

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\setup.ps1 -CreateShortcuts -LaunchAfterSetup
```

To build a portable self-contained folder that runs on any Windows 10/11 x64 PC without installing .NET:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1
```

## Documentation

- [Setup Guide (`SETUP.md`)](SETUP.md) — requirements, installation, usage, and shortcuts.
- [Architecture (`ARCHITECTURE.md`)](ARCHITECTURE.md) — solution layout, OCR pipeline, and layout-reconstruction design.
