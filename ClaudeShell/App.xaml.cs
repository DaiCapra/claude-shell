using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ClaudeShell;

public partial class App : Application
{
    const string MutexName = "ClaudeShell.SingleInstance";
    const string ShowRequestName = "ClaudeShell.ShowRequest";
    static readonly IntPtr PerMonitorAwareV2 = new(-4);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    const int AsfwAny = -1;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool AllowSetForegroundWindow(int processId);

    readonly SettingsStore _store = new();
    readonly IProjectLauncher _launcher = new ProcessProjectLauncher();

    AppSettings _settings = new();
    Mutex? _mutex;
    MainWindow? _window;
    SettingsWindow? _settingsWindow;
    GlobalHotKey? _hotKey;
    System.Windows.Forms.NotifyIcon? _tray;
    System.Windows.Forms.ToolStripMenuItem? _hotKeyStatusItem;
    DispatcherTimer? _retryTimer;
    EventWaitHandle? _showRequest;
    ManualResetEvent? _listenerExit;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Must run before any window exists. Without it the process is DPI
        // unaware, so screen bounds, cursor and window rects are in different
        // coordinate spaces on monitors with different scaling, and the popup
        // lands on the wrong screen.
        SetProcessDpiAwarenessContext(PerMonitorAwareV2);

        DispatcherUnhandledException += (_, args) => Log.Error("Unhandled UI exception.", args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error("Unhandled exception.", args.ExceptionObject as Exception);

        _mutex = new Mutex(true, MutexName, out var isFirst);

        if (!isFirst)
        {
            Log.Info("Another instance is already running, exiting.");

            // Wake the running instance so the second launch isn't silent.
            // We were just launched by the user, so we hold foreground rights;
            // pass them on so the popup can take focus.
            AllowSetForegroundWindow(AsfwAny);

            using (var request = new EventWaitHandle(false, EventResetMode.AutoReset, ShowRequestName))
            {
                request.Set();
            }

            Log.Info("Asked the running instance to show the popup.");
            Shutdown();

            return;
        }

        Log.Info($"Started (version {typeof(App).Assembly.GetName().Version}, pid {Environment.ProcessId}).");
        WatchSystemEvents();

        _settings = _store.Load();

        var hidden = new HiddenProjects(_settings.Hidden);
        hidden.Changed += () =>
        {
            _settings = _settings with { Hidden = hidden.Snapshot };
            _store.Save(_settings);
        };

        var viewModel = new MainViewModel(new ProjectScanner(), _launcher, hidden: hidden);

        viewModel.SortOrder = _settings.SortOrder;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainViewModel.SortOrder))
            {
                _settings = _settings with { SortOrder = viewModel.SortOrder };
                _store.Save(_settings);
            }
        };

        _window = new MainWindow(viewModel);

        var handle = new WindowInteropHelper(_window).EnsureHandle();

        _hotKey = new GlobalHotKey(handle, () => _window.ShowPopup("hotkey"));

        _tray = CreateTray();

        _retryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _retryTimer.Tick += OnRetryTick;

        RegisterHotKeyOrWarn();

        StartShowRequestListener();
    }

    void StartShowRequestListener()
    {
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, ShowRequestName);
        _listenerExit = new ManualResetEvent(false);

        var request = _showRequest;
        var exit = _listenerExit;

        new Thread(() => ListenForShowRequests(request, exit)) { IsBackground = true, Name = "ShowRequest listener" }.Start();
    }

    void ListenForShowRequests(WaitHandle request, WaitHandle exit)
    {
        var handles = new[] { request, exit };

        try
        {
            while (WaitHandle.WaitAny(handles) == 0)
            {
                Dispatcher.BeginInvoke(() => OnShowRequest());
            }
        }
        catch (ObjectDisposedException)
        {
            // Disposed in OnExit while waiting.
        }
    }

    void OnShowRequest()
    {
        if (_hotKey is not null && !_hotKey.IsRegistered && _settingsWindow is null)
        {
            RegisterHotKeyOrWarn();
        }

        _window?.ShowPopup("second launch");
    }

    void RegisterHotKeyOrWarn()
    {
        if (RegisterHotKey(_settings.HotKey))
        {
            _retryTimer?.Stop();

            return;
        }

        WarnHotKeyTaken();
        _retryTimer?.Start();
    }

    void OnRetryTick(object? sender, EventArgs e)
    {
        // Settings holds the hotkey off on purpose while it is open.
        if (_settingsWindow is not null)
        {
            return;
        }

        if (RegisterHotKey(_settings.HotKey))
        {
            _retryTimer!.Stop();
            UpdateHotKeyStatus();
            Log.Info("Hotkey registered on retry.");
        }
    }

    void WarnHotKeyTaken() =>
        _tray?.ShowBalloonTip(
            5000,
            "Claude Shell",
            $"{_settings.HotKey.Display} is taken by another app. Pick another in Settings.",
            System.Windows.Forms.ToolTipIcon.Warning);

    // Monitor, power and session changes are the usual suspects when the
    // popup stops appearing after a long run, so record them. Resume and
    // logon can also drop the hotkey, so re-assert it there.
    void WatchSystemEvents()
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += (_, _) =>
            Log.Info($"Display settings changed: {string.Join(", ", System.Windows.Forms.Screen.AllScreens.Select(s => s.Bounds))}.");
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, args) =>
        {
            Log.Info($"Power mode changed: {args.Mode}.");

            if (args.Mode == Microsoft.Win32.PowerModes.Resume)
            {
                // These events fire on a system thread, so hop to the UI thread.
                Dispatcher.BeginInvoke(() => ReassertHotKey("resume"));
            }
        };
        Microsoft.Win32.SystemEvents.SessionSwitch += (_, args) =>
        {
            Log.Info($"Session switch: {args.Reason}.");

            if (args.Reason is Microsoft.Win32.SessionSwitchReason.SessionUnlock
                or Microsoft.Win32.SessionSwitchReason.SessionLogon
                or Microsoft.Win32.SessionSwitchReason.RemoteConnect)
            {
                Dispatcher.BeginInvoke(() => ReassertHotKey(args.Reason.ToString()));
            }
        };
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Info($"Exiting (code {e.ApplicationExitCode}).");

        _retryTimer?.Stop();
        _listenerExit?.Set();
        _showRequest?.Dispose();
        _listenerExit?.Dispose();

        _hotKey?.Dispose();

        if (_tray is not null)
        {
            _tray.Visible = false;
            _tray.Dispose();
        }

        _mutex?.Dispose();

        base.OnExit(e);
    }

    bool RegisterHotKey(HotKeySetting hotKey)
    {
        var registered = _hotKey!.Register((uint)hotKey.Modifiers, (uint)KeyInterop.VirtualKeyFromKey(hotKey.Key));
        UpdateHotKeyStatus();

        return registered;
    }

    void ReassertHotKey(string reason)
    {
        // Settings owns the hotkey while it is open and re-registers it on close.
        if (_hotKey is null || _settingsWindow is not null)
        {
            return;
        }

        Log.Info($"Re-asserting hotkey after {reason}.");

        if (!_hotKey.IsRegistered)
        {
            RegisterHotKeyOrWarn();

            return;
        }

        // Registration can be lost silently. Re-registering heals that. On failure
        // GlobalHotKey tries to restore the previous combo.
        if (RegisterHotKey(_settings.HotKey))
        {
            Log.Info("Hotkey re-registered.");
        }
        else if (_hotKey.IsRegistered)
        {
            Log.Info("Hotkey refresh failed, previous combo kept.");
        }
        else
        {
            // Another app grabbed it in the gap: warn and keep retrying.
            Log.Warn("Hotkey lost during refresh.");
            RegisterHotKeyOrWarn();
        }
    }

    void UpdateHotKeyStatus()
    {
        if (_hotKeyStatusItem is null)
        {
            return;
        }

        if (_settingsWindow is not null)
        {
            _hotKeyStatusItem.Text = "Hotkey: paused while Settings is open";
        }
        else if (_hotKey?.IsRegistered == true)
        {
            _hotKeyStatusItem.Text = $"Hotkey: {_settings.HotKey.Display} (active)";
        }
        else
        {
            _hotKeyStatusItem.Text = $"Hotkey: {_settings.HotKey.Display} is taken - retrying";
        }
    }

    bool ChangeHotKey(HotKeySetting hotKey)
    {
        // Registering checks the combo is free.
        if (!RegisterHotKey(hotKey))
        {
            return false;
        }

        _settings = _settings with { HotKey = hotKey };
        _store.Save(_settings);

        // Keep it paused while Settings is open, so pressing it again reaches the
        // shortcut box instead of opening the popup. Closing re-registers it.
        if (_settingsWindow is not null)
        {
            _hotKey!.Unregister();
            UpdateHotKeyStatus();
        }

        return true;
    }

    void OpenSettingsFolder()
    {
        Directory.CreateDirectory(_store.Folder);
        _launcher.OpenInExplorer(_store.Folder);
    }

    void ShowSettings()
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();

            return;
        }

        // Switch the hotkey off while settings is open, so pressing it
        // reaches the shortcut box instead of opening the popup.
        _hotKey!.Unregister();

        _settingsWindow = new SettingsWindow(_settings.HotKey, ChangeHotKey, OpenSettingsFolder);
        // Must come after the assignment, or the status would read as "taken".
        UpdateHotKeyStatus();
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            RegisterHotKeyOrWarn();
        };
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    System.Windows.Forms.NotifyIcon CreateTray()
    {
        var menu = new System.Windows.Forms.ContextMenuStrip();
        _hotKeyStatusItem = new System.Windows.Forms.ToolStripMenuItem { Enabled = false };
        menu.Items.Add(_hotKeyStatusItem);
        menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
        menu.Items.Add("Open", null, (_, _) => _window?.ShowPopup("tray menu"));
        menu.Items.Add("Settings", null, (_, _) => ShowSettings());
        menu.Items.Add("Quit", null, (_, _) => Quit());

        var tray = new System.Windows.Forms.NotifyIcon
        {
            Icon = LoadIcon(),
            Text = "Claude Shell",
            ContextMenuStrip = menu,
            Visible = true
        };

        tray.MouseClick += (_, args) =>
        {
            if (args.Button == System.Windows.Forms.MouseButtons.Left)
            {
                _window?.ShowPopup("tray click");
            }
        };

        return tray;
    }

    static System.Drawing.Icon LoadIcon()
    {
        var resource = GetResourceStream(new Uri("pack://application:,,,/Assets/icon.ico"));

        using var stream = resource.Stream;

        return new System.Drawing.Icon(stream, System.Windows.Forms.SystemInformation.SmallIconSize);
    }

    void Quit()
    {
        if (_window is not null)
        {
            _window.AllowClose = true;
        }

        Shutdown();
    }
}
