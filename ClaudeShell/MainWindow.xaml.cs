using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ClaudeShell;

public partial class MainWindow : Window
{
    readonly MainViewModel _viewModel;
    readonly PopupState _state = new();

    public MainWindow(MainViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;

        InitializeComponent();

        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Selected) && viewModel.Selected is not null)
            {
                ProjectList.ScrollIntoView(viewModel.Selected);
            }
        };
    }

    public bool AllowClose { get; set; }

    // Deferred so a tray menu (or the taskbar) finishes taking back focus
    // first; otherwise its focus change deactivates and hides the popup.
    public void ShowPopup(string source)
    {
        Log.Info($"Open requested ({source}).");
        Dispatcher.BeginInvoke(DispatcherPriority.Background, ShowNow);
    }

    void ShowNow()
    {
        // Hotkey while open: close instead of reopening.
        if (_state.ShouldToggleClosed(IsVisible, IsActive))
        {
            Log.Info("Toggle: hiding.");
            Hide();
            return;
        }

        try
        {
            // Place before Show so the first frame is already on the target monitor.
            // The post-Show call below still runs if the pre-Show rect was empty.
            new WindowInteropHelper(this).EnsureHandle();
            CenterOnCursorScreen();

            // Deactivation before the next activation is ignored (see OnDeactivated).
            _state.Showing();
            Show();
            CenterOnCursorScreen();
            BringToForeground();
            var activated = Activate();

            if (!IsActive)
            {
                // Topmost toggle forces the z-order change Windows needs to grant activation.
                // Flip and restore, so the window keeps the Topmost set in XAML.
                var wasTopmost = Topmost;
                Topmost = !wasTopmost;
                Topmost = wasTopmost;
                activated = Activate();
                Log.Info($"Activation retry: active={IsActive}.");
            }

            try
            {
                _viewModel.Filter = "";
                _viewModel.Refresh();
            }
            catch (Exception e)
            {
                Log.Error("Refreshing projects failed.", e);
            }

            FilterBox.Focus();
            FilterBox.SelectAll();

            var handle = new WindowInteropHelper(this).Handle;
            var foregroundIsUs = GetForegroundWindow() == handle;

            // WPF only raises Activated when its IsActive flips, and IsActive can
            // be stale (left true after a hide that never sent WM_ACTIVATE). If we
            // really own the foreground now, arm directly so the next
            // deactivation hides the popup instead of being ignored.
            if (foregroundIsUs)
            {
                _state.Activated();
            }

            GetWindowRect(handle, out var rect);
            Log.Info(
                $"Shown: visible={IsVisible}, activated={activated}, active={IsActive}, " +
                $"foregroundIsUs={foregroundIsUs}, " +
                $"rect=({rect.Left},{rect.Top})-({rect.Right},{rect.Bottom}), projects={_viewModel.Projects.Count}.");
        }
        catch (Exception e)
        {
            Log.Error("Showing the popup failed.", e);
        }
    }

    // CenterScreen only applies on the first Show. Re-center every time on
    // the monitor under the mouse, so the popup follows where you're working
    // and a monitor change while hidden can't leave it off-screen.
    void CenterOnCursorScreen()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var screen = System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position);
        var area = screen.WorkingArea;

        // Moving onto a monitor with different scaling resizes the window
        // (WM_DPICHANGED), so center a second time with the new size.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            if (!GetWindowRect(handle, out var rect))
            {
                Log.Warn($"GetWindowRect failed (error={Marshal.GetLastWin32Error()}).");
                return;
            }

            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;

            // An unshown window may report 0x0; nothing to center yet.
            if (width == 0 || height == 0)
            {
                return;
            }

            var x = area.Left + Math.Max(0, (area.Width - width) / 2);
            var y = area.Top + Math.Max(0, (area.Height - height) / 2);

            if (rect.Left == x && rect.Top == y)
            {
                return;
            }

            if (!SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, SwpNoSize | SwpNoZOrder | SwpNoActivate))
            {
                Log.Warn($"SetWindowPos failed (error={Marshal.GetLastWin32Error()}).");
                return;
            }
        }
    }

    // We're allowed to take the foreground because we're handling our own
    // hotkey, or a second launch called AllowSetForegroundWindow for us.
    // Don't AttachThreadInput to the foreground thread: sharing input with
    // another app's UI thread (often Explorer) can hang it or leave its
    // modifier keys stuck.
    void BringToForeground()
    {
        var handle = new WindowInteropHelper(this).Handle;
        var foreground = GetForegroundWindow();

        if (foreground == handle)
        {
            return;
        }

        var setForeground = SetForegroundWindow(handle);
        BringWindowToTop(handle);

        Log.Info($"BringToForeground: previous=0x{foreground:X}, setForeground={setForeground}.");
    }

    const uint SwpNoSize = 0x0001;
    const uint SwpNoZOrder = 0x0004;
    const uint SwpNoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    static extern bool BringWindowToTop(IntPtr hWnd);

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        _state.Activated();
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);

        if (!_state.ShouldHideOnDeactivate())
        {
            Log.Info("Deactivated before first activation, ignoring.");
            return;
        }

        Log.Info("Deactivated, hiding.");
        Hide();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);

        switch (e.Key)
        {
            case Key.Escape:
                Hide();
                e.Handled = true;
                break;

            case Key.Down:
                _viewModel.MoveSelection(1);
                e.Handled = true;
                break;

            case Key.Up:
                _viewModel.MoveSelection(-1);
                e.Handled = true;
                break;

            case Key.Enter:
                Launch(Keyboard.Modifiers);
                e.Handled = true;
                break;
        }
    }

    void Launch(ModifierKeys modifiers)
    {
        if (_viewModel.Selected is null)
        {
            return;
        }

        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            _viewModel.OpenClaude();
        }
        else
        {
            _viewModel.OpenInExplorer();
        }

        Hide();
    }

    void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ProjectItem item })
        {
            _viewModel.Hide(item);
            FilterBox.Focus();
        }
    }

    // Clicking a row gives it focus (needed for it to select). Hand focus
    // back to the filter box so typing keeps working.
    void OnListMouseUp(object sender, MouseButtonEventArgs e) => FilterBox.Focus();

    void OnSortDropDownClosed(object? sender, EventArgs e) => FilterBox.Focus();

    void OnItemDoubleClick(object sender, MouseButtonEventArgs e)
    {
        Launch(ModifierKeys.None);
    }
}
