using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;

namespace Kadr;

public partial class MainWindow : Window
{
    private WindowState previousWindowState;
    private NativeRect previousWindowBounds, previousVisibleBounds;
    private WindowChrome? previousWindowChrome;
    private ResizeMode previousResizeMode;
    private bool fullscreen, interactiveResize, ignoreClose, closingTransition;

    public MainWindow(string? initialPath = null)
    {
        InitializeComponent();
        UiText.Attach(Resources);
        Player.ApplySettings(PlayerSettings.Load());
        Player.EnableSystemMediaControls = true;
        Player.FilesSelected += OpenFiles;
        Player.FullscreenRequested += Fullscreen;
        Player.SourceChanged += UpdateTitle;
        UiText.Changed += UpdateTitle;
        Activated += (_, _) => Player.ApplySettings(PlayerSettings.Load());
        DpiChanged += (_, _) => Player.UpdateAmbient();
        SourceInitialized += (_, _) => ((HwndSource)PresentationSource.FromVisual(this)).AddHook(HandleWindowMessage);
        if (SystemParameters.ClientAreaAnimation) PlayerSurface.Opacity = 0;
        ContentRendered += (_, _) =>
        {
            if (!closingTransition && PlayerSurface.Opacity < 1) KadrPlayer.Fade(PlayerSurface, 1);
        };
        if (initialPath is not null)
        {
            Player.ShowLoadingVideo();
            Loaded += async (_, _) => await Player.OpenAsync(initialPath);
        }
        Closed += (_, _) =>
        {
            UiText.Changed -= UpdateTitle;
            Player.Dispose();
        };
    }

    private void UpdateTitle()
    {
        var appName = UiText.Get("Кадр", "Kadr");
        Title = Player.SourcePath is { } path ? $"{Path.GetFileName(path)} — {appName}" : appName;
    }

    private void OpenSettings(object sender, RoutedEventArgs e)
    {
        var dialog = new SettingsWindow(this, Player.Settings);
        if (dialog.ShowDialog() == true) Player.ApplySettings(dialog.Settings);
    }

    private void DropFiles(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) OpenFiles(files);
    }

    private async void OpenFiles(IEnumerable<string> files)
    {
        foreach (var file in files.Where(File.Exists))
        {
            if (Player.SourcePath is null) await Player.OpenAsync(file);
            else new MainWindow(file).Show();
        }
    }

    private void WindowKeyPressed(object sender, KeyEventArgs e)
    {
        if (!Player.IsKeyboardFocusWithin) Player.KeyPressed(sender, e);
    }

    private async void ClosingWindow(object? sender, CancelEventArgs e)
    {
        if (ignoreClose) return;
        if (closingTransition) { e.Cancel = true; return; }
        e.Cancel = true;
        closingTransition = true;
        try
        {
            if (!await Player.ConfirmCloseAsync()) return;
            if (BeginCloseAnimation()) return;
            await Task.Yield();
            FinishClosing();
        }
        finally
        {
            if (!closingAnimation) closingTransition = false;
        }
    }

    private bool closingAnimation;

    private bool BeginCloseAnimation()
    {
        if (!SystemParameters.ClientAreaAnimation || !IsVisible || WindowState == WindowState.Minimized)
            return false;

        closingAnimation = true;
        KadrPlayer.Fade(PlayerSurface, 0, FinishClosing, TimeSpan.FromMilliseconds(150));
        return true;
    }

    private void FinishClosing()
    {
        ignoreClose = true;
        Close();
    }

    private void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseWindow(object sender, RoutedEventArgs e) => Close();

    private void Fullscreen()
    {
        if (closingTransition) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (fullscreen)
        {
            fullscreen = false;
            MoveWindowTo(hwnd, previousWindowState == WindowState.Maximized ? previousWindowBounds : previousVisibleBounds);
            ResizeMode = previousResizeMode;
            WindowChrome.SetWindowChrome(this, previousWindowChrome);
            WindowState = previousWindowState;
            MarkFullscreen(hwnd, false);
            Header.Visibility = Visibility.Visible;
            Player.SetFullscreen(false);
            return;
        }

        if (!TryGetMonitorBounds(hwnd, out var bounds) || !GetWindowRect(hwnd, out previousVisibleBounds)) return;
        previousWindowState = WindowState;
        WindowState = WindowState.Normal;
        if (!GetWindowRect(hwnd, out previousWindowBounds))
        {
            WindowState = previousWindowState;
            return;
        }

        previousWindowChrome = WindowChrome.GetWindowChrome(this);
        previousResizeMode = ResizeMode;
        WindowChrome.SetWindowChrome(this, null);
        ResizeMode = ResizeMode.NoResize;
        if (!MoveWindowTo(hwnd, bounds.Monitor))
        {
            ResizeMode = previousResizeMode;
            WindowChrome.SetWindowChrome(this, previousWindowChrome);
            WindowState = previousWindowState;
            return;
        }

        fullscreen = true;
        Header.Visibility = Visibility.Collapsed;
        Player.SetFullscreen(true);
        MarkFullscreen(hwnd, true);
    }

    private static bool MoveWindowTo(nint hwnd, NativeRect rectangle)
    {
        const uint noZOrder = 0x0004, noActivate = 0x0010, frameChanged = 0x0020;
        return SetWindowPos(hwnd, 0, rectangle.Left, rectangle.Top,
            rectangle.Right - rectangle.Left, rectangle.Bottom - rectangle.Top,
            noZOrder | noActivate | frameChanged);
    }

    private static void MarkFullscreen(nint hwnd, bool enabled)
    {
        try
        {
            var taskbar = (ITaskbarList2)(object)new TaskbarList();
            try
            {
                taskbar.HrInit();
                taskbar.MarkFullscreenWindow(hwnd, enabled);
            }
            finally { Marshal.ReleaseComObject(taskbar); }
        }
        catch (COMException e)
        {
            System.Diagnostics.Debug.WriteLine(e);
        }
    }

    [ComImport, Guid("56FDF344-FD6D-11D0-958A-006097C9A090")]
    private class TaskbarList { }

    [ComImport, Guid("602D4995-B13A-429B-A66E-1935E44F4317"),
     InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITaskbarList2
    {
        void HrInit();
        void AddTab(nint hwnd);
        void DeleteTab(nint hwnd);
        void ActivateTab(nint hwnd);
        void SetActiveAlt(nint hwnd);
        void MarkFullscreenWindow(nint hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
    }

    private nint HandleWindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int getMinMaxInfo = 0x0024;
        const int windowPositionChanging = 0x0046;
        const int enterSizeMove = 0x0231;
        const int exitSizeMove = 0x0232;
        switch (message)
        {
            case enterSizeMove:
                interactiveResize = true;
                break;
            case windowPositionChanging when interactiveResize:
                PrepareTopResize(hwnd, lParam);
                break;
            case exitSizeMove:
                interactiveResize = false;
                break;
            case getMinMaxInfo:
                ConstrainMaximizedWindow(hwnd, lParam);
                break;
        }
        return 0;
    }

    private void PrepareTopResize(nint hwnd, nint position)
    {
        const uint noSize = 0x0001, noMove = 0x0002, noCopyBits = 0x0100;
        var proposed = Marshal.PtrToStructure<NativeWindowPosition>(position);
        if ((proposed.Flags & (noSize | noMove)) != 0 || !GetWindowRect(hwnd, out var current) ||
            proposed.Y == current.Top || proposed.Height == current.Bottom - current.Top) return;

        // The top edge moves the window origin as it resizes. Avoid copying pixels from the old origin.
        proposed.Flags |= noCopyBits;
        Marshal.StructureToPtr(proposed, position, false);
    }

    private void ConstrainMaximizedWindow(nint hwnd, nint lParam)
    {
        if (!TryGetMonitorBounds(hwnd, out var bounds)) return;
        var limits = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        var area = bounds.Work;
        limits.MaxPosition = new NativePoint { X = area.Left - bounds.Monitor.Left, Y = area.Top - bounds.Monitor.Top };
        limits.MaxSize = new NativePoint { X = area.Right - area.Left, Y = area.Bottom - area.Top };
        Marshal.StructureToPtr(limits, lParam, false);
    }

    [DllImport("user32.dll")]
    private static extern nint MonitorFromWindow(nint hwnd, uint flags);

    private static bool TryGetMonitorBounds(nint hwnd, out MonitorInfo bounds)
    {
        const uint nearest = 2;
        var monitor = MonitorFromWindow(hwnd, nearest);
        bounds = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        return monitor != 0 && GetMonitorInfo(monitor, ref bounds);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out NativeRect bounds);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo { public NativePoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeWindowPosition { public nint Window, InsertAfter; public int X, Y, Width, Height; public uint Flags; }

}
