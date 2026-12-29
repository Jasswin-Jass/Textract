# Textract — Setup Guide

Textract is a lightweight, 100% offline Windows 10/11 utility that lets you **select any area on your screen** (video, image, document, app), highlights the text inside *only* that area, and copies whatever you select in its **exact original format** — indentation, line breaks, blank lines, spacing, and symbols preserved.

No extra modes, no saved screenshots, no external OCR setup.

---

## Requirements

| Requirement | Notes |
| :--- | :--- |
| **Windows 10 (2004 / Build 19041+) or Windows 11** | No Windows OCR language packs required (uses bundled PP-OCRv5 ONNX models) |
| **Visual C++ 2015–2022 Redistributable (x64)** | Required by `onnxruntime.dll`. Install via `winget install Microsoft.VCRedist.2015+.x64` if OCR fails to start on a fresh PC |
| **.NET 10 SDK** *(only if building from source)* | Install via `winget install Microsoft.DotNet.SDK.10`. Not required for the portable self-contained build in `dist\` |

---

## Option 1 — Quick Setup (From Source)

If you downloaded a **ZIP** from GitHub, extract it first (you can run `Get-ChildItem -Recurse | Unblock-File` inside the folder if Windows blocks scripts).

Open PowerShell in the `Textract` folder and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\setup.ps1 -CreateShortcuts -LaunchAfterSetup
```

This checks prerequisites, builds Release, runs all automated tests (including real PP-OCRv5 accuracy tests), creates Desktop and Start Menu shortcuts with the Textract icon, and launches Textract into the system tray.

---

## Option 2 — Portable Self-Contained Build (Any Windows PC)

```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1
```

Copy `dist\Textract-win-x64\` to any Windows 10/11 x64 machine and run `Textract.exe` — no .NET or model downloads needed.

---

## How to Use

1. Press **`Ctrl + Alt + Space`** (customizable in Settings).
2. **Drag a rectangle** around the exact area you want (the screen freezes quietly in memory and everything outside your box dims).
3. Textract scans **only** that rectangle using offline **PP-OCRv5**.
4. Either:
   - Press **`Ctrl + C`** / click **`Copy all`** to copy everything inside the box, **or**
   - **Drag across specific words/lines** inside the box (double-click a word, triple-click a line, `Ctrl + Drag` for multiple selections, `Ctrl + A` to select all) and press **`Ctrl + C`** / click **`Copy`**.
5. Paste anywhere — code keeps its exact indentation, operators, brackets, and newlines; letters and documents keep their paragraphs, blank lines, and spacing.

Other quick actions:
- **Draw outside the box** or click **`New area`** to scan a different region.
- **`Esc`** clears your word sub-selection first, then resets the area, then closes.
- **Double-clicking the Desktop shortcut** while Textract is already running opens the compact Settings window (with a **Select area** button).

---

## Where Data Is Stored
- **Settings:** `%AppData%\Textract\settings.json`
- **Logs:** `%LocalAppData%\Textract\logs\textract.log`
- **Screen frames:** Never written to disk — kept only in RAM during selection and cleared on close.


