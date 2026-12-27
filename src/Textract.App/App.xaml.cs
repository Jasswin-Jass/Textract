using System.Threading;
using System.Windows;
using System.Windows.Forms;
using Textract.App.Native;
using Textract.App.Ocr;
using Textract.App.Services;
using Textract.App.Views;
using Textract.Core.Models;
using Textract.Core.Utilities;

namespace Textract.App;

public partial class App : System.Windows.Application
{
    private const string SingleInstanceMutexName = @"Local\Textract_SingleInstance_Mutex_v1";
    private const string ActivateEventName = @"Local\Textract_Activate_Event_v1";
    private const string CaptureEventName = @"Local\Textract_Capture_Event_v1";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private EventWaitHandle? _captureEvent;
    private RegisteredWaitHandle? _activateWaitHandle;
    private RegisteredWaitHandle? _captureWaitHandle;

    private SettingsStore _settingsStore = new();
    private AppSettings _settings = new();
    private RapidOcrService? _ocrService;
    private GlobalHotkeyManager? _hotkeys;
    private TrayIconService? _trayIcon;
    private CaptureController? _captureController;
    private SettingsWindow? _openSettingsWindow;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += (_, args) =>
        {
            Logger.Error("Unhandled UI exception.", args.Exception);
            System.Windows.MessageBox.Show(
                $"Textract hit an unexpected error:\n\n{args.Exception.Message}\n\nLog: {Logger.LogFilePath}",
                "Textract",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                Logger.Error("Unhandled domain exception.", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Logger.Error("Unobserved task exception.", args.Exception);
            args.SetObserved();
        };

        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));
        bool startCapture = e.Args.Any(a => a.Equals("--capture", StringComparison.OrdinalIgnoreCase));
        bool startSettings = e.Args.Any(a => a.Equals("--settings", StringComparison.OrdinalIgnoreCase));

        _singleInstanceMutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            SignalExistingInstance(startCapture);
            Shutdown();
            return;
        }

        RegisterActivationSignals();

        _settings = _settingsStore.Load();
        Logger.Info("Textract started.");

        _ocrService = new RapidOcrService();
        _ocrService.WarmUpAsync();

        _trayIcon = new TrayIconService(_settings);
        _captureController = new CaptureController(_ocrService, () => _settings, _trayIcon);

        _trayIcon.CaptureRequested += () => _ = Dispatcher.InvokeAsync(() => _captureController.StartCaptureAsync());
        _trayIcon.SettingsRequested += () => Dispatcher.InvokeAsync(OpenSettings);
        _trayIcon.StartupToggled += enabled =>
        {
            _settings.LaunchAtStartup = enabled;
            StartupService.SetEnabled(enabled);
            _settingsStore.Save(_settings);
        };
        _trayIcon.ExitRequested += () => Dispatcher.Invoke(Shutdown);

        _hotkeys = new GlobalHotkeyManager();
        RegisterHotkey(showErrorToast: true);

        if (startSettings)
        {
            OpenSettings();
        }
        else if (startCapture)
        {
            _ = Dispatcher.InvokeAsync(() => _captureController.StartCaptureAsync());
        }
        else if (!startMinimized)
        {
            ShowReadyToast();
        }
    }

    private static void SignalExistingInstance(bool capture)
    {
        var eventName = capture ? CaptureEventName : ActivateEventName;
        try
        {
            if (EventWaitHandle.TryOpenExisting(eventName, out var existing))
            {
                using (existing) { existing.Set(); }
            }
        }
        catch (Exception ex)
        {
            Logger.Warn($"Could not signal existing instance: {ex.Message}");
        }
    }

    private void RegisterActivationSignals()
    {
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        _captureEvent = new EventWaitHandle(false, EventResetMode.AutoReset, CaptureEventName);

        _activateWaitHandle = ThreadPool.RegisterWaitForSingleObject(
            _activateEvent,
            (_, _) => Dispatcher.InvokeAsync(OpenSettings),
            null, Timeout.Infinite, executeOnlyOnce: false);

        _captureWaitHandle = ThreadPool.RegisterWaitForSingleObject(
            _captureEvent,
            (_, _) => Dispatcher.InvokeAsync(() => _captureController?.StartCaptureAsync()),
            null, Timeout.Infinite, executeOnlyOnce: false);
    }

    private void ShowReadyToast()
    {
        var actions = new List<ToastWindow.ToastAction>
        {
            new("Select area", () => _ = Dispatcher.InvokeAsync(() => _captureController?.StartCaptureAsync())),
            new("Settings", () => Dispatcher.InvokeAsync(OpenSettings))
        };
        var toast = new ToastWindow(
            "Textract is running",
            $"Press {_settings.CaptureHotkeyDisplay} to select an area",
            actions,
            durationSeconds: 4.5);
        toast.Show();
    }

    private void RegisterHotkey(bool showErrorToast)
    {
        if (_hotkeys is null || _captureController is null) return;

        var (ok, err) = _hotkeys.Register(
            GlobalHotkeyManager.CaptureHotkeyId,
            _settings.CaptureModifiers,
            _settings.CaptureKey,
            () => _ = Dispatcher.InvokeAsync(() => _captureController.StartCaptureAsync()));

        if (!ok && err is not null)
        {
            Logger.Warn(err);
            if (showErrorToast) _trayIcon?.ShowBalloon("Shortcut conflict", err, ToolTipIcon.Warning);
        }
    }

    private void OpenSettings()
    {
        if (_openSettingsWindow is not null)
        {
            if (_openSettingsWindow.WindowState == WindowState.Minimized)
                _openSettingsWindow.WindowState = WindowState.Normal;
            _openSettingsWindow.Show();
            _openSettingsWindow.Activate();
            _openSettingsWindow.Topmost = true;
            _openSettingsWindow.Topmost = false;
            _openSettingsWindow.Focus();
            return;
        }

        _openSettingsWindow = new SettingsWindow(_settings, _settingsStore.SettingsPath);
        _openSettingsWindow.CaptureRequested += () =>
        {
            _ = Dispatcher.InvokeAsync(async () =>
            {
                await Task.Delay(120);
                if (_captureController is not null)
                    await _captureController.StartCaptureAsync();
            });
        };
        _openSettingsWindow.Closed += (_, _) => _openSettingsWindow = null;

        if (_openSettingsWindow.ShowDialog() == true && _openSettingsWindow.SavedSettings is not null)
        {
            _settings = _openSettingsWindow.SavedSettings;
            _settingsStore.Save(_settings);
            _trayIcon?.UpdateSettings(_settings);
            RegisterHotkey(showErrorToast: true);
            Logger.Info("Settings saved and shortcut updated.");
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Logger.Info("Textract exiting.");
        _activateWaitHandle?.Unregister(null);
        _captureWaitHandle?.Unregister(null);
        _activateEvent?.Dispose();
        _captureEvent?.Dispose();
        _hotkeys?.Dispose();
        _trayIcon?.Dispose();
        _ocrService?.Dispose();
        if (_singleInstanceMutex is not null)
        {
            try { _singleInstanceMutex.ReleaseMutex(); } catch { }
            _singleInstanceMutex.Dispose();
        }
        base.OnExit(e);
    }
}
