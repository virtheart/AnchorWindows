using System;
using System.ComponentModel;
using AnchorWindows.DesignSystem;
using AnchorWindows.Model;
using AnchorWindows.Settings;
using H.NotifyIcon;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AnchorWindows.Services;

/// <summary>
/// 通知区域图标（对标 Mac MenuBarController）：常驻显示下一个计时的剩余分钟数，
/// 左键 = 新建 / 取消草稿并唤出浮窗，右键 = Settings / History / 额度 /
/// Always on Desktop / Quit，与桌面浮窗右键菜单一致。
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private readonly AppSettings _settings;
    private readonly TimerManager _timers;
    private TaskbarIcon? _icon;
    private MenuFlyout? _menu;
    private ToggleMenuFlyoutItem? _alwaysOnDesktopItem;
    private MenuFlyoutItem? _quotaItem;

    public TrayIconService()
    {
        _settings = AppSettings.Shared;
        _timers = TimerManager.Shared;
        _settings.PropertyChanged += OnSettingsChanged;
        _timers.Changed += OnTimersChanged;
        Create();
        UpdateTooltip();
    }

    /// <summary>左键点击托盘图标：没草稿就新建一条并展开输入，有草稿则取消它。</summary>
    public event Action? OpenRequested;

    public event Action? SettingsRequested;
    public event Action? HistoryRequested;
    public event Action? ExitRequested;

    private void Create()
    {
        App.Log("tray: create start");
        var leftClick = new XamlUICommand();
        leftClick.ExecuteRequested += (_, _) => OpenRequested?.Invoke();

        _menu = BuildMenu();
        var icon = new TaskbarIcon
        {
            ToolTipText = "Anchor",
            IconSource = new BitmapImage(new Uri("ms-appx:///Assets/TrayIcon.ico")),
            LeftClickCommand = leftClick,
            ContextFlyout = _menu,
        };
        icon.ForceCreate(false);
        _icon = icon;
        App.Log("tray: ForceCreate done");
    }

    /// <summary>
    /// 原生托盘菜单只认 <see cref="XamlUICommand"/>，不会触发 MenuFlyoutItem.Click，
    /// 也不渲染 FontIcon，因此全部走命令、不设图标。
    /// </summary>
    private MenuFlyout BuildMenu()
    {
        var flyout = new MenuFlyout();

        var settings = new MenuFlyoutItem { Text = Loc.T("Settings") };
        settings.Command = Command(() => SettingsRequested?.Invoke());
        flyout.Items.Add(settings);

        var history = new MenuFlyoutItem { Text = Loc.T("History") };
        history.Command = Command(() => HistoryRequested?.Invoke());
        flyout.Items.Add(history);

        _quotaItem = new MenuFlyoutItem { IsEnabled = false };
        UpdateQuotaText();
        flyout.Items.Add(_quotaItem);

        flyout.Items.Add(new MenuFlyoutSeparator());

        _alwaysOnDesktopItem = new ToggleMenuFlyoutItem
        {
            Text = Loc.T("Always on Desktop"),
            IsChecked = _settings.AlwaysOnDesktop,
        };
        _alwaysOnDesktopItem.Command = Command(() =>
        {
            _settings.AlwaysOnDesktop = !_settings.AlwaysOnDesktop;
            _alwaysOnDesktopItem.IsChecked = _settings.AlwaysOnDesktop;
        });
        flyout.Items.Add(_alwaysOnDesktopItem);

        flyout.Items.Add(new MenuFlyoutSeparator());

        var quit = new MenuFlyoutItem { Text = Loc.T("Quit") };
        quit.Command = Command(() => ExitRequested?.Invoke());
        flyout.Items.Add(quit);

        flyout.Opening += (_, _) => RefreshMenu();
        return flyout;
    }

    private void RefreshMenu()
    {
        UpdateQuotaText();
        if (_alwaysOnDesktopItem is not null)
        {
            _alwaysOnDesktopItem.IsChecked = _settings.AlwaysOnDesktop;
            _alwaysOnDesktopItem.Text = Loc.T("Always on Desktop");
        }
    }

    private void UpdateQuotaText()
    {
        if (_quotaItem is null)
        {
            return;
        }
        var e = Entitlements.Shared;
        _quotaItem.Text = e.IsPro
            ? Loc.T("PRO — unlimited reminders")
            : Loc.T("Free — %lld of %lld active", _timers.ActiveCount, e.ActiveLimit ?? e.FreeActiveLimit);
    }

    private static XamlUICommand Command(Action? action)
    {
        var command = new XamlUICommand();
        command.ExecuteRequested += (_, _) => action?.Invoke();
        return command;
    }

    private void OnTimersChanged()
    {
        UpdateTooltip();
    }

    /// <summary>托盘提示：剩余分钟数 + 「类型 · 标题」，没有计时时只显示 Anchor。</summary>
    private void UpdateTooltip()
    {
        if (_icon is null)
        {
            return;
        }

        var next = _timers.NextTimer;
        if (next is null)
        {
            _icon.ToolTipText = "Anchor";
            return;
        }

        var minutes = Math.Max(0, (int)Math.Ceiling(next.Remaining(_timers.Now) / 60));
        var title = (next.Title ?? string.Empty).Trim();
        var label = title.Length == 0 || next.HasLegacyPlaceholderTitle
            ? next.ModeTitle
            : $"{next.ModeTitle} · {title}";
        _icon.ToolTipText = $"{Loc.T("%lld min", minutes)} · {label}";
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppSettings.AlwaysOnDesktop):
            case nameof(AppSettings.IsPro):
            case nameof(AppSettings.Language):
                RefreshMenu();
                break;
        }
    }

    public void Dispose()
    {
        _settings.PropertyChanged -= OnSettingsChanged;
        _timers.Changed -= OnTimersChanged;
        _icon?.Dispose();
        _icon = null;
    }
}
