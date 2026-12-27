# Textract — Architecture & Codebase Guide

Textract is a minimal, modular **.NET 10 (WPF)** desktop app split into two focused projects:
- **`Textract.Core`** (`net10.0`) — pure, platform-independent layout, selection, pixel helpers, and settings.
- **`Textract.App`** (`net10.0-windows10.0.19041.0`) — Win32 hotkey/capture, bundled offline **PP-OCRv5** (`RapidOcrNet`), system tray, and matte Windows 11-inspired UI.

---

## Solution Structure

```text
Textract/
├── Textract.sln
├── src/
│   ├── Textract.Core/
│   │   ├── Models/
│   │   │   ├── OcrModels.cs          # PixelRect, OcrWord, OcrLine, OcrDocument, SelectionRange, SmartChip
│   │   │   └── AppSettings.cs        # Shortcut, AutoCopyAfterAreaSelect, Toast, PauseMedia, Startup
│   │   ├── Text/
│   │   │   ├── ExactLayoutFormatter.cs # Single unified formatter preserving exact indentation, blank lines, spacing & symbols
│   │   │   ├── LayoutAnalyzer.cs     # Row organization wrapper, URL/email chip detection, Median helper
│   │   │   └── SelectionEngine.cs    # Word hit-testing, drag, Shift-extend, double/triple-click, Ctrl multi-select, Ctrl+A
│   │   ├── Imaging/
│   │   │   └── ImagePreprocessor.cs  # BGRA32 Crop helper & solid-black DRM surface detector
│   │   └── Utilities/
│   │       ├── HotkeyFormatter.cs    # Display formatting (Win+Ctrl+Alt+Shift), validation, known conflict checks
│   │       └── SettingsStore.cs      # Atomic JSON load/save (%AppData%\Textract\settings.json)
│   │
│   └── Textract.App/
│       ├── Assets/
│       │   ├── textract.png / .ico   # Multi-size (16–256 px) transparent app icon embedded as resources
│       │   └── IconFactory.cs        # Loads embedded icon + active-capture tray dot
│       ├── Native/
│       │   ├── Win32Interop.cs       # RegisterHotKey, MonitorFromPoint, GetDpiForMonitor, SetWindowPos, SendInput, DWM dark title bar
│       │   └── GlobalHotkeyManager.cs# Message-only HwndSource listening for WM_HOTKEY
│       ├── Capture/
│       │   └── ScreenCaptureService.cs # Ephemeral Win32 BitBlt(SRCCOPY | CAPTUREBLT) monitor capture + buffer zeroing on Dispose
│       ├── Ocr/
│       │   └── RapidOcrService.cs    # Offline PP-OCRv5 ONNX engine (RapidOcrNet 4.2.0), warm-loaded on startup, RGB dark-mode inversion, word boxes
│       ├── Services/
│       │   ├── CaptureController.cs  # Orchestrates capture → overlay → retry-safe clipboard copy → toast
│       │   ├── TrayIconService.cs    # Minimal matte WinForms NotifyIcon context menu
│       │   ├── ClipboardService.cs   # Retry-safe clipboard writer (handles CLIPBRD_E_CANT_OPEN)
│       │   ├── StartupService.cs     # HKCU\...\Run auto-start toggle
│       │   └── Logger.cs             # Rotating file log (%LocalAppData%\Textract\logs)
│       ├── Theme/ModernTheme.xaml    # Restrained matte neutral palette (#1C1C1C / #242424 / #3A3A3A / #2B7DE9)
│       ├── Views/
│       │   ├── OverlayWindow.xaml/.cs  # Two-step snip-an-area (4-rect dim cutout) → select-text-inside-area HUD
│       │   ├── SettingsWindow.xaml/.cs # Compact settings dialog & running-state hub
│       │   └── ToastWindow.xaml/.cs    # Quiet bottom-right confirmation toast (+ Open link for URLs)
│       └── App.xaml / App.xaml.cs    # Single-instance mutex + named EventWaitHandle wake-up signals
│
├── tests/Textract.Tests/
│   ├── ExactLayoutFormatterTests.cs  # Python 4-space, JS 2-space, letters/blank lines/wide gaps, split operators
│   ├── SelectionEngineTests.cs       # Drag, reverse drag, double/triple-click, Ctrl multi-select, Select All
│   ├── CoreUtilitiesTests.cs         # DRM check, SettingsStore round-trip, HotkeyFormatter, URL/email chips
│   └── RapidOcrEndToEndTests.cs      # Real PP-OCRv5 dark-mode code (balanced.py, two_sum.py), letter, and BitBlt capture
└── scripts/
    ├── setup.ps1                     # Build Release, run tests, create shortcuts with icon, refresh shell icon cache
    └── publish.ps1                   # Create portable self-contained dist\Textract-win-x64 bundle
```

---

## Data Flow

```mermaid
flowchart TD
    A["Global Hotkey (Ctrl+Alt+Space)"] --> B["ScreenCaptureService (Win32 BitBlt into RAM)"]
    B --> C["OverlayWindow Phase 1: Drag Area (4-rect dim cutout)"]
    C --> D["RapidOcrService (PP-OCRv5 on ONLY cropped area)"]
    D --> D1["Smooth RGB invert if dark background"]
    D1 --> E["Word-level CTC bounding boxes strictly inside box"]
    E --> F["OverlayWindow Phase 2: Select words or Copy all"]
    F --> G["ExactLayoutFormatter (same-baseline merge, char_w indent, row_h blank lines, spacing)"]
    G --> H["ClipboardService (retry-safe)"]
    H --> I["ToastWindow"]
    B -. "Dispose: Array.Clear pixels" .-> J["Zeroed RAM buffer"]
```

---

## Why This Design Is Accurate & Minimal
1. **Area-first capture eliminates bleed-through:** Only the user's drawn rectangle is ever sent to OCR, so surrounding browser sidebars, video titles, and unrelated diagrams can never leak into the selection.
2. **Bundled `PP-OCRv5` ONNX (`RapidOcrNet 4.2.0`):** Outperforms built-in `Windows.Media.Ocr` on programming symbols (`[]`, `{}`, `!=`, `==`, `=`, quotes, operators), requires zero external downloads or OS language packs, and warms up asynchronously at app launch.
3. **Smooth dark-mode inversion (`255 - channel`):** Preserves 100% of anti-aliasing while presenting dark-theme code (`VS Code`, YouTube tutorials) in the black-on-white polarity that `PP-OCRv5` reads best — cleanly recovering `seen = {}`, `need = target - n`, `pairs = {")": "(", "]": "[", ...}`, and `== 0`.
4. **Single `ExactLayoutFormatter`:** One unified algorithm reconstructs visual rows, leading indentation, blank lines, and internal spacing identically for code, letters, and aligned columns — removing the need for manual mode switching.
5. **No duplicate-instance popup:** Re-launching `Textract.exe` signals a named `EventWaitHandle` (`Local\Textract_Activate_Event_v1` or `Local\Textract_Capture_Event_v1`) so double-clicking the Desktop shortcut smoothly opens the app window instead of displaying a warning dialog.
