using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using AnchorWindows.DesignSystem;
using AnchorWindows.Model;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml;

namespace AnchorWindows;

/// <summary>
/// 常驻应用（对标 Mac AnchorApp.AppDelegate）：启动只拉起浮窗和托盘图标，
/// 不弹主窗口；设置 / 历史窗口按需创建。所有窗口共享同一份 AppSettings 与 TimerManager。
/// </summary>
public partial class App : Application
{
    private TrayIconService? _tray;
    private HotKeyService? _hotKeys;
    private SettingsWindow? _settingsWindow;
    private HistoryWindow? _historyWindow;
    private DispatcherQueueTimer? _fullscreenTimer;
    private bool _isFullscreenForeground;

    public static App Instance { get; private set; } = null!;

    public AppSettings Settings => AppSettings.Shared;

    public WidgetWindow Widget { get; private set; } = null!;

    public App()
    {
        InitializeComponent();
        Instance = this;
        UnhandledException += (_, e) => Log("UNHANDLED " + e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Log("OnLaunched");
        var dispatcher = DispatcherQueue.GetForCurrentThread()!;

        SoundService.Shared.WarmUp();
        ToastService.Initialize();
        ToastService.Activated += ShowWidget;

        TimerManager.Shared.FullScreenReminderRequested += OnFullScreenReminderRequested;
        FullScreenReminderPresenter.Shared.Initialize(dispatcher);
        TimerManager.Shared.Start(dispatcher);
        AnchorWindows.Services.SyncService.Shared.Attach(dispatcher);

        Widget = new WidgetWindow();
        Widget.SettingsRequested += ShowSettings;
        Widget.HistoryRequested += ShowHistory;
        Widget.QuitRequested += ExitApp;
        Log("widget created");

        _tray = new TrayIconService();
        _tray.OpenRequested += OnTrayOpenRequested;
        _tray.SettingsRequested += ShowSettings;
        _tray.HistoryRequested += ShowHistory;
        _tray.ExitRequested += ExitApp;
        Log("tray created");

        _hotKeys = new HotKeyService(Settings);
        _hotKeys.OpenWidgetRequested += ToggleWidgetVisibility;
        _hotKeys.CancelLastRequested += CancelLastReminder;
        _hotKeys.FastShortcutRequested += CreateFastTimer;

        Settings.PropertyChanged += OnSettingsChanged;

        SyncWidgetVisibility();
        StartFullscreenWatcher();

        // 套餐 / 每日创建额度：先装本地缓存，再向服务端核对
        Entitlements.Shared.Bootstrap();
        // 创建被拦截时把设置窗口带到对应页面（TimerManager 不直接依赖窗口）
        Entitlements.RequireSignIn += () => dispatcher.TryEnqueue(() => ShowSettingsPage(selectAccount: true));
        Entitlements.RequireUpgrade += () => dispatcher.TryEnqueue(() =>
        {
            ShowSettingsPage(selectPlan: true);
            _settingsWindow?.RequestUpgrade();
        });

        // 启动即要求登录：未登录直接把设置窗口停在账号页
        if (!AccountService.Shared.IsSignedIn)
        {
            ShowSettingsPage(selectAccount: true);
        }
        Log("startup complete");
    }

    internal static void Log(string message)
    {
        try
        {
            System.IO.File.AppendAllText(@"C:\Temp\anchor_boot.log",
                $"{DateTime.Now:HH:mm:ss.fff} {message}\r\n");
        }
        catch
        {
        }
    }

    // ------------------------------------------------------------------ 显隐

    /// <summary>与 Mac 一致：菜单栏模式 / 不显示在桌面 / 全屏时隐藏，任一成立就藏。</summary>
    private bool ShouldHideWidget =>
        Settings.MenuBarMode
        || !Settings.AlwaysOnDesktop
        || (Settings.HideInFullscreen && _isFullscreenForeground);

    private void SyncWidgetVisibility()
    {
        if (Widget is null)
        {
            return;
        }
        if (ShouldHideWidget)
        {
            Widget.HideWidget();
        }
        else if (!Widget.IsWidgetVisible)
        {
            Widget.ShowWidget();
        }
    }

    private void ShowWidget()
    {
        if (Widget is null)
        {
            return;
        }
        if (!Settings.AlwaysOnDesktop)
        {
            Settings.AlwaysOnDesktop = true;
        }
        Widget.ShowWidget();
        Widget.Activate();
    }

    /// <summary>托盘左键 = 浮窗的「+ / ×」：有草稿先取消，没有就新建并展开输入。</summary>
    private void OnTrayOpenRequested()
    {
        if (TimerManager.Shared.Draft is { } draft)
        {
            TimerManager.Shared.Delete(draft.Id);
            return;
        }
        ShowWidget();
        TimerManager.Shared.CreateDefault();
    }

    private void ToggleWidgetVisibility()
    {
        if (Widget.IsWidgetVisible)
        {
            Widget.HideWidget();
        }
        else
        {
            ShowWidget();
        }
    }

    /// <summary>取消最近创建的一条已提交计时（对标 Cancel Last Reminder）。</summary>
    private void CancelLastReminder()
    {
        var timers = TimerManager.Shared;
        var last = timers.Active
            .Where(t => timers.Submitted.Contains(t.Id))
            .OrderByDescending(t => t.CreatedAt)
            .FirstOrDefault();
        if (last is not null)
        {
            timers.Delete(last.Id);
        }
    }

    private void CreateFastTimer(int minutes)
    {
        ShowWidget();
        var mode = Settings.DefaultCreationType == 1 ? TimerMode.Task : TimerMode.Reminder;
        TimerManager.Shared.Create(string.Empty, Math.Max(1, minutes) * 60.0, mode);
    }

    private void OnFullScreenReminderRequested(TimerReminder timer)
    {
        FullScreenReminderPresenter.Shared.Present(timer);
    }

    // ------------------------------------------------------------------ 全屏检测

    /// <summary>
    /// Windows 没有「全屏 space」；用「前台窗口是否盖满它所在屏幕」判定。
    /// 桌面 / 任务栏 / 本程序自己的窗口不算，1s 轮询只在打开开关时跑。
    /// </summary>
    private void StartFullscreenWatcher()
    {
        _fullscreenTimer?.Stop();
        _fullscreenTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
        _fullscreenTimer.Interval = TimeSpan.FromSeconds(1);
        _fullscreenTimer.IsRepeating = true;
        _fullscreenTimer.Tick += (_, _) => SyncFullscreenState();
        _fullscreenTimer.Start();
        SyncFullscreenState();
    }

    private void SyncFullscreenState()
    {
        if (!Settings.HideInFullscreen)
        {
            if (_isFullscreenForeground)
            {
                _isFullscreenForeground = false;
                SyncWidgetVisibility();
            }
            return;
        }

        var value = IsFullscreenForeground();
        if (value == _isFullscreenForeground)
        {
            return;
        }
        _isFullscreenForeground = value;
        SyncWidgetVisibility();
    }

    private static bool IsFullscreenForeground()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var className = GetClassName(hwnd);
        if (className is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
        {
            return false;
        }

        if (!GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        var monitor = Monitors.FullForWindow(hwnd);
        const int tolerance = 2;
        return rect.Left <= monitor.Left + tolerance
            && rect.Top <= monitor.Top + tolerance
            && rect.Right >= monitor.Right - tolerance
            && rect.Bottom >= monitor.Bottom - tolerance;
    }

    // ------------------------------------------------------------------ 设置

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppSettings.AlwaysOnDesktop):
            case nameof(AppSettings.MenuBarMode):
            case nameof(AppSettings.HideInFullscreen):
                SyncWidgetVisibility();
                break;
        }
    }

    // ------------------------------------------------------------------ 独立窗口

    private void ShowSettings() => ShowSettingsPage();

    private void ShowSettingsPage(bool selectAccount = false, bool selectPlan = false)
    {
        if (_settingsWindow is null)
        {
            _settingsWindow = new SettingsWindow(startOnAccount: selectAccount);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }
        else if (selectAccount)
        {
            _settingsWindow.SelectAccount();
        }
        if (selectPlan)
        {
            _settingsWindow.SelectGeneral();
        }
        _settingsWindow.Activate();
    }

    private void ShowHistory()
    {
        if (_historyWindow is null)
        {
            _historyWindow = new HistoryWindow();
            _historyWindow.Closed += (_, _) => _historyWindow = null;
        }
        _historyWindow.Activate();
    }

    private void ExitApp()
    {
        _fullscreenTimer?.Stop();
        _tray?.Dispose();
        _tray = null;
        _hotKeys?.Dispose();
        _hotKeys = null;
        TimerManager.Shared.Stop();
        FullScreenReminderPresenter.Shared.DismissAll();
        Widget.CloseForExit();
        _settingsWindow?.Close();
        _historyWindow?.Close();
        Environment.Exit(0);
    }

    // ------------------------------------------------------------------ 原生

    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder buffer, int maxCount);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    private static string GetClassName(IntPtr hwnd)
    {
        var buffer = new StringBuilder(256);
        return GetClassName(hwnd, buffer, buffer.Capacity) > 0 ? buffer.ToString() : string.Empty;
    }
}
