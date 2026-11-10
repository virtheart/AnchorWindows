using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using AnchorWindows.DesignSystem;
using AnchorWindows.Model;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.Graphics;
using Windows.System;
using DispatcherQueue = Microsoft.UI.Dispatching.DispatcherQueue;
using DispatcherQueueTimer = Microsoft.UI.Dispatching.DispatcherQueueTimer;
using Windows.UI;
using WinRT.Interop;

namespace AnchorWindows;

/// <summary>
/// 全屏虚化提醒（对标 Mac ScreenNotificationView / NotificationPanel）：
/// 桌面大幅虚化 + 底部渐硬压暗，中间浮出 REMINDER / TASK COMPLETED、标题和
/// Close / Snooze 按钮。多屏按设置铺到所有屏 / 活动屏 / 鼠标屏。
/// </summary>
public sealed partial class FullScreenReminderWindow : Window
{
    private const int DwmWindowCornerPreference = 33;
    private const int DwmBorderColor = 34;
    private const int DwmCornerDoNotRound = 1;
    private const int DwmColorNone = unchecked((int)0xFFFFFFFE);
    private const int CaptureDownsample = 24;

    private readonly TimerReminder _timer;
    private readonly FullScreenReminderPresenter _presenter;
    private readonly MonitorArea _monitor;
    private readonly TransparentWindow _transparent;
    private readonly nint _hwnd;
    private readonly bool _isDark;
    private readonly Color _ink;
    private bool _closing;
    private bool _closed;
    private DispatcherQueueTimer? _closeFallback;
    private bool _backdropApplied;
    private Border? _snoozePanel;

    public FullScreenReminderWindow(TimerReminder timer, MonitorArea monitor,
        FullScreenReminderPresenter presenter)
    {
        _timer = timer;
        _monitor = monitor;
        _presenter = presenter;

        InitializeComponent();
        _hwnd = WindowNative.GetWindowHandle(this);
        Title = "Anchor";
        ApplyChrome();
        _transparent = TransparentWindow.Apply(this);
        ScreenCapture.ExcludeFromCapture(_hwnd);

        AppWindow.MoveAndResize(new RectInt32(monitor.Left, monitor.Top, monitor.Width, monitor.Height));
        AppWindow.IsShownInSwitchers = false;
        if (AppWindow.Presenter is OverlappedPresenter presenter2)
        {
            presenter2.SetBorderAndTitleBar(false, false);
            presenter2.IsResizable = false;
            presenter2.IsMaximizable = false;
            presenter2.IsMinimizable = false;
            presenter2.IsAlwaysOnTop = true;
        }

        _isDark = ResolveIsDark(AppSettings.Shared.FullScreenAppearance);
        _ink = _isDark ? Colors.White : Colors.Black;

        BuildContent();
        ApplyBackdropLayers();
        CaptureBackdrop();

        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (_snoozePanel is not null)
            {
                HideSnoozeMenu();
                return;
            }
            _presenter.Dismiss();
        };
        LayoutRoot.KeyboardAccelerators.Add(escape);
        LayoutRoot.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            if (_snoozePanel is not null && !IsInside(_snoozePanel, e.OriginalSource as DependencyObject))
            {
                HideSnoozeMenu();
            }
        }), true);
        LayoutRoot.KeyDown += (_, e) =>
        {
            if (e.Key == VirtualKey.Escape)
            {
                e.Handled = true;
                if (_snoozePanel is not null)
                {
                    HideSnoozeMenu();
                    return;
                }
                _presenter.Dismiss();
            }
        };

        Closed += OnClosed;
        LayoutRoot.Loaded += OnLoaded;
    }

    private static bool ResolveIsDark(FullScreenAppearance appearance) => appearance switch
    {
        FullScreenAppearance.Dark => true,
        FullScreenAppearance.Light => false,
        _ => !IsSystemLightTheme(),
    };

    /// <summary>Auto 跟随系统应用主题：AppsUseLightTheme = 0 表示深色。</summary>
    private static bool IsSystemLightTheme()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch
        {
            return false;
        }
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        LayoutRoot.Focus(FocusState.Programmatic);
        RaiseAboveTopmost();

        // OverlappedPresenter 的置顶和任务栏 / 浮窗同属 topmost 波段，激活不保证
        // 压过它们；窗口出现后再抬一次，确保盖住任务栏与 Widget。
        var raiseTimer = DispatcherQueue.CreateTimer();
        raiseTimer.Interval = TimeSpan.FromMilliseconds(250);
        raiseTimer.IsRepeating = false;
        raiseTimer.Tick += (_, _) =>
        {
            raiseTimer.Stop();
            RaiseAboveTopmost();
        };
        raiseTimer.Start();

        var fade = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = TimeSpan.FromSeconds(0.26),
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(fade, LayoutRoot);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var story = new Storyboard();
        story.Children.Add(fade);
        story.Begin();

        var contentFade = new DoubleAnimation
        {
            From = 0,
            To = 1,
            Duration = TimeSpan.FromSeconds(0.32),
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(contentFade, ContentPanel);
        Storyboard.SetTargetProperty(contentFade, "Opacity");

        var slide = new DoubleAnimation
        {
            From = -24,
            To = -34,
            Duration = TimeSpan.FromSeconds(0.32),
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(slide, ContentTranslate);
        Storyboard.SetTargetProperty(slide, "Y");

        var contentStory = new Storyboard();
        contentStory.Children.Add(contentFade);
        contentStory.Children.Add(slide);
        contentStory.Begin();
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _closed = true;
        _closeFallback?.Stop();
        _closeFallback = null;
        _transparent.Dispose();
        _presenter.Remove(this);
    }

    // ------------------------------------------------------------------ 内容

    private void BuildContent()
    {
        var isTask = _timer.Mode == TimerMode.Task;
        BadgeText.Text = Loc.T(isTask ? "TASK COMPLETED" : "REMINDER");
        BadgeText.Foreground = new SolidColorBrush(WithAlpha(_ink, 0.55));
        TitleText.Text = _timer.DisplayTitle;
        TitleText.Foreground = new SolidColorBrush(_ink);

        ButtonRow.Children.Add(BuildActionButton("Close", "\uE7A7", filled: true,
            () => _presenter.Dismiss()));
        ButtonRow.Children.Add(BuildActionButton("Snooze", "\uE823", filled: false,
            ShowSnoozeMenu));

        DismissAllButton.Background = new SolidColorBrush(Colors.Transparent);
        DismissAllButton.Foreground = new SolidColorBrush(WithAlpha(_ink, 0.80));
        if (DismissAllButton.Content is TextBlock dismissText)
        {
            dismissText.Text = Loc.T("Dismiss All");
            dismissText.Foreground = new SolidColorBrush(WithAlpha(_ink, 0.80));
        }

        UpdateQueue(presenterPending: _presenter.PendingCount);
    }

    internal void UpdateQueue(int presenterPending)
    {
        QueueRow.Visibility = presenterPending > 0 ? Visibility.Visible : Visibility.Collapsed;
        QueueText.Text = Loc.T("%lld more waiting", presenterPending);
        QueueText.Foreground = new SolidColorBrush(WithAlpha(_ink, 0.55));
    }

    private Border BuildActionButton(string title, string glyph, bool filled, Action action)
    {
        var ink = new SolidColorBrush(_ink);
        var border = new Border
        {
            Height = 38,
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(18, 0, 18, 0),
            BorderThickness = new Thickness(filled ? 0 : 1),
            BorderBrush = new SolidColorBrush(WithAlpha(_ink, filled ? 0 : 0.38)),
            Background = new SolidColorBrush(WithAlpha(_ink, filled ? 0.17 : 0)),
            IsTabStop = true,
        };

        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        panel.Children.Add(new FontIcon
        {
            Glyph = glyph,
            FontSize = 16,
            Foreground = ink,
            VerticalAlignment = VerticalAlignment.Center,
        });
        panel.Children.Add(new TextBlock
        {
            Text = Loc.T(title),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = ink,
            VerticalAlignment = VerticalAlignment.Center,
        });
        border.Child = panel;

        border.PointerEntered += (_, _) =>
        {
            border.Background = new SolidColorBrush(WithAlpha(_ink, filled ? 0.24 : 0.10));
        };
        border.PointerExited += (_, _) =>
        {
            border.Background = new SolidColorBrush(WithAlpha(_ink, filled ? 0.17 : 0));
        };
        border.Tapped += (_, e) =>
        {
            e.Handled = true;
            action();
        };
        return border;
    }

    /// <summary>
    /// 提醒窗是 topmost，独立弹层（MenuFlyout）会落在它下面收不到点击，
    /// 因此选项直接画在窗内。
    /// </summary>
    private void ShowSnoozeMenu()
    {
        if (_snoozePanel is not null)
        {
            HideSnoozeMenu();
            return;
        }

        var stack = new StackPanel { Spacing = 2 };
        foreach (var minutes in new[] { 5, 10, 15 })
        {
            var label = new TextBlock
            {
                Text = Loc.T("Snooze for %lld minutes", minutes),
                FontSize = 13.5,
                Foreground = new SolidColorBrush(_ink),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var row = new Border
            {
                Height = 34,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 0, 16, 0),
                Background = new SolidColorBrush(Colors.Transparent),
                Child = label,
            };
            var value = minutes;
            row.PointerEntered += (_, _) =>
                row.Background = new SolidColorBrush(WithAlpha(_ink, 0.10));
            row.PointerExited += (_, _) =>
                row.Background = new SolidColorBrush(Colors.Transparent);
            row.Tapped += (_, e) =>
            {
                e.Handled = true;
                HideSnoozeMenu();
                _presenter.Dismiss();
                TimerManager.Shared.Create(_timer.Title, value * 60.0, _timer.Mode);
            };
            stack.Children.Add(row);
        }

        _snoozePanel = new Border
        {
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(6),
            BorderThickness = new Thickness(1),
            BorderBrush = new SolidColorBrush(WithAlpha(_ink, 0.18)),
            Background = new SolidColorBrush(_isDark
                ? Color.FromArgb(0xF0, 0x2C, 0x2C, 0x2E)
                : Color.FromArgb(0xF5, 0xFF, 0xFF, 0xFF)),
            Child = stack,
            IsTabStop = false,
        };

        SnoozeMenuLayer.Children.Add(_snoozePanel);
        _snoozePanel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _snoozePanel.DesiredSize;

        FrameworkElement target = ButtonRow.Children.OfType<Border>().ElementAtOrDefault(1)
            ?? (FrameworkElement)LayoutRoot;
        var origin = target.TransformToVisual(LayoutRoot).TransformPoint(new Point(0, 0));
        var left = origin.X + target.ActualWidth - size.Width;
        var top = origin.Y - size.Height - 10;
        Canvas.SetLeft(_snoozePanel, Math.Max(8, left));
        Canvas.SetTop(_snoozePanel, Math.Max(8, top));
    }

    private void HideSnoozeMenu()
    {
        if (_snoozePanel is null)
        {
            return;
        }
        SnoozeMenuLayer.Children.Remove(_snoozePanel);
        _snoozePanel = null;
    }

    private void DismissAllButton_Click(object sender, RoutedEventArgs e) => _presenter.DismissAll();

    private static bool IsInside(DependencyObject ancestor, DependencyObject? source)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, ancestor))
            {
                return true;
            }
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    // ------------------------------------------------------------------ 背景

    /// <summary>
    /// 桌面虚化：截屏 → 大幅降采样 → 拉回整屏；再用纵向 alpha 蒙版做「底部实、
    /// 往上渐隐到透明」——对标 Mac 的 MaskedVisualEffectBlur，而不是整屏均匀一层灰。
    /// </summary>
    private void CaptureBackdrop()
    {
        var monitor = _monitor;
        Task.Run(() =>
        {
            var frame = ScreenCapture.Capture(monitor.Left, monitor.Top,
                monitor.Width, monitor.Height, CaptureDownsample);
            if (frame is null)
            {
                return;
            }
            DispatcherQueue.TryEnqueue(() => ApplyBackdrop(frame));
        });
    }

    private void ApplyBackdrop(ScreenCapture.Frame frame)
    {
        if (_closing || _backdropApplied)
        {
            return;
        }
        _backdropApplied = true;

        try
        {
            ApplyFadeAlpha(frame.Bgra, frame.Width, frame.Height);

            var bitmap = new WriteableBitmap(frame.Width, frame.Height);
            using (var stream = bitmap.PixelBuffer.AsStream())
            {
                stream.Position = 0;
                stream.Write(frame.Bgra, 0, frame.Bgra.Length);
            }
            bitmap.Invalidate();

            var image = new Image
            {
                Source = bitmap,
                Stretch = Stretch.Fill,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                IsHitTestVisible = false,
            };
            BackdropHost.Children.Insert(0, image);
        }
        catch (Exception ex)
        {
            App.Log($"reminder backdrop failed: {ex.Message}");
        }
    }

    /// <summary>
    /// 把 ReminderFadeStops 直接烘进像素 alpha：WinUI 3 的 Shape 没有 OpacityMask，
    /// 与其再叠一层合成蒙版，不如在降采样后的 BGRA 上逐行插值，显示时拉伸依然平滑。
    /// </summary>
    private static void ApplyFadeAlpha(byte[] bgra, int width, int height)
    {
        if (height <= 1)
        {
            return;
        }

        var stops = DMDesign.ReminderFadeStops;
        for (var y = 0; y < height; y++)
        {
            var location = 1.0 - (double)y / (height - 1);
            var alpha = 0.0;
            for (var i = 0; i < stops.Length - 1; i++)
            {
                var (a0, l0) = stops[i];
                var (a1, l1) = stops[i + 1];
                if (location <= l1)
                {
                    var t = l1 - l0 <= 0 ? 1 : Math.Clamp((location - l0) / (l1 - l0), 0, 1);
                    alpha = a0 + (a1 - a0) * t;
                    break;
                }
                alpha = a1;
            }

            var value = (byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255);
            var row = y * width * 4;
            for (var x = 0; x < width; x++)
            {
                bgra[row + x * 4 + 3] = value;
            }
        }
    }

    private void ApplyBackdropLayers()
    {
        var dim = _isDark ? Colors.Black : Colors.White;
        var gradient = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
        };
        gradient.GradientStops.Add(new GradientStop { Offset = 0.00, Color = WithAlpha(dim, 0) });
        gradient.GradientStops.Add(new GradientStop { Offset = 0.35, Color = WithAlpha(dim, 0) });
        gradient.GradientStops.Add(new GradientStop { Offset = 0.40, Color = WithAlpha(dim, DMDesign.ReminderDimBottom * 0.18) });
        gradient.GradientStops.Add(new GradientStop { Offset = 0.50, Color = WithAlpha(dim, DMDesign.ReminderDimBottom * 0.44) });
        gradient.GradientStops.Add(new GradientStop { Offset = 0.60, Color = WithAlpha(dim, DMDesign.ReminderDimBottom * 0.70) });
        gradient.GradientStops.Add(new GradientStop { Offset = 0.72, Color = WithAlpha(dim, DMDesign.ReminderDimBottom * 0.92) });
        gradient.GradientStops.Add(new GradientStop { Offset = 1.00, Color = WithAlpha(dim, DMDesign.ReminderDimBottom) });
        DimLayer.Fill = gradient;
    }

    private static Color WithAlpha(Color color, double alpha) =>
        Color.FromArgb((byte)Math.Round(Math.Clamp(alpha, 0, 1) * 255), color.R, color.G, color.B);

    // ------------------------------------------------------------------ 收起

    internal void BeginDismiss()
    {
        if (_closing)
        {
            return;
        }
        _closing = true;

        var fade = new DoubleAnimation
        {
            From = LayoutRoot.Opacity,
            To = 0,
            Duration = TimeSpan.FromSeconds(0.22),
            EnableDependentAnimation = true,
        };
        Storyboard.SetTarget(fade, LayoutRoot);
        Storyboard.SetTargetProperty(fade, "Opacity");
        var story = new Storyboard();
        story.Children.Add(fade);
        story.Completed += (_, _) => CloseOnce();
        story.Begin();

        // 兜底：全屏窗口透明后如果 Storyboard.Completed 没回调（曾实测卡住一次），
        // 窗口会变成看不见但仍拦截全屏点击的幽灵窗，必须强制关掉。
        _closeFallback = DispatcherQueue.CreateTimer();
        _closeFallback.Interval = TimeSpan.FromMilliseconds(400);
        _closeFallback.IsRepeating = false;
        _closeFallback.Tick += (_, _) =>
        {
            _closeFallback?.Stop();
            _closeFallback = null;
            CloseOnce();
        };
        _closeFallback.Start();
    }

    private void CloseOnce()
    {
        if (_closed)
        {
            return;
        }
        _closed = true;
        _closeFallback?.Stop();
        _closeFallback = null;
        Close();
    }

    private void ApplyChrome()
    {
        try
        {
            var corner = DwmCornerDoNotRound;
            DwmSetWindowAttribute(_hwnd, DwmWindowCornerPreference, ref corner, sizeof(int));
            var border = DwmColorNone;
            DwmSetWindowAttribute(_hwnd, DwmBorderColor, ref border, sizeof(int));
        }
        catch
        {
        }
    }

    private void RaiseAboveTopmost() =>
        SetWindowPos(_hwnd, new nint(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint insertAfter, int x, int y, int cx, int cy, uint flags);
}

/// <summary>
/// 全屏提醒队列（对标 Mac ScreenNotificationPresenter）：多条同时到点时排队，
/// 当前一条关掉后再接上下一条，绝不互相顶掉。
/// </summary>
public sealed class FullScreenReminderPresenter
{
    public static FullScreenReminderPresenter Shared { get; } = new();

    private readonly Queue<TimerReminder> _queue = new();
    private readonly List<FullScreenReminderWindow> _windows = new();
    private DispatcherQueue? _dispatcher;
    private DispatcherQueueTimer? _autoCloseTimer;
    private DispatcherQueueTimer? _nextTimer;
    private long _lastDismissAt;

    public bool IsPresenting => _windows.Count > 0;
    public int PendingCount => _queue.Count;

    public void Initialize(DispatcherQueue dispatcher) => _dispatcher = dispatcher;

    public void Present(TimerReminder timer)
    {
        if (_dispatcher is null)
        {
            return;
        }
        if (_dispatcher.HasThreadAccess)
        {
            PresentCore(timer);
        }
        else
        {
            _dispatcher.TryEnqueue(() => PresentCore(timer));
        }
    }

    private void PresentCore(TimerReminder timer)
    {
        if (_windows.Count > 0)
        {
            if (_queue.All(t => t.Id != timer.Id))
            {
                _queue.Enqueue(timer);
                NotifyQueue();
            }
            return;
        }
        Show(timer);
    }

    private void Show(TimerReminder timer)
    {
        var settings = AppSettings.Shared;
        var screens = TargetScreens(settings.ScreenTarget);
        foreach (var screen in screens)
        {
            var window = new FullScreenReminderWindow(timer, screen, this);
            _windows.Add(window);
            window.Activate();
        }
        NotifyQueue();

        if (settings.AutoCloseNotification)
        {
            _autoCloseTimer?.Stop();
            _autoCloseTimer = _dispatcher!.CreateTimer();
            _autoCloseTimer.Interval = TimeSpan.FromSeconds(10);
            _autoCloseTimer.IsRepeating = false;
            _autoCloseTimer.Tick += (_, _) => Dismiss();
            _autoCloseTimer.Start();
        }
    }

    /// <summary>关闭当前这条；队列里还有就接着显示下一条。0.25s 冷却挡住连点。</summary>
    public void Dismiss()
    {
        var stamp = Environment.TickCount64;
        if (stamp - _lastDismissAt <= 250)
        {
            return;
        }
        _lastDismissAt = stamp;

        _autoCloseTimer?.Stop();
        _autoCloseTimer = null;

        if (_windows.Count == 0)
        {
            ShowNextIfNeeded();
            return;
        }

        var closing = _windows.ToList();
        _windows.Clear();
        foreach (var window in closing)
        {
            window.BeginDismiss();
        }

        _nextTimer?.Stop();
        _nextTimer = _dispatcher?.CreateTimer();
        if (_nextTimer is null)
        {
            return;
        }
        _nextTimer.Interval = TimeSpan.FromMilliseconds(240);
        _nextTimer.IsRepeating = false;
        _nextTimer.Tick += (_, _) =>
        {
            _nextTimer?.Stop();
            _nextTimer = null;
            ShowNextIfNeeded();
        };
        _nextTimer.Start();
    }

    public void DismissAll()
    {
        _queue.Clear();
        _lastDismissAt = 0;
        Dismiss();
    }

    internal void Remove(FullScreenReminderWindow window)
    {
        _windows.Remove(window);
    }

    private void ShowNextIfNeeded()
    {
        if (_windows.Count > 0 || _queue.Count == 0)
        {
            NotifyQueue();
            return;
        }
        var next = _queue.Dequeue();
        Show(next);
    }

    private void NotifyQueue()
    {
        foreach (var window in _windows.ToList())
        {
            window.UpdateQueue(_queue.Count);
        }
    }

    private static IReadOnlyList<MonitorArea> TargetScreens(ScreenTarget target)
    {
        switch (target)
        {
            case ScreenTarget.ActiveScreen:
                var foreground = GetForegroundWindow();
                return new[]
                {
                    foreground != IntPtr.Zero
                        ? Monitors.FullForWindow(foreground)
                        : Monitors.PrimaryFull(),
                };
            case ScreenTarget.ScreenUnderMouse:
                return new[] { Monitors.FullUnderCursor() };
            default:
                var all = Monitors.AllFull();
                return all.Count > 0 ? all : new[] { Monitors.PrimaryFull() };
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}
