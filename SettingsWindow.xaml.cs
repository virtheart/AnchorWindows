using System;
using System.ComponentModel;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using AnchorWindows.Settings.Panes;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace AnchorWindows;

/// <summary>设置窗口：左侧系统设置式导航，右侧每个页签一页。</summary>
public sealed partial class SettingsWindow : Window
{
    private const int WindowWidth = 920;
    private const int WindowHeight = 620;

    private readonly AppSettings _settings = AppSettings.Shared;
    private string _selectedTag = "general";
    private bool _sized;
    private readonly bool _startOnAccount;

    /// <summary>startOnAccount：启动即要求登录时，把设置窗口直接停在账号页。</summary>
    public SettingsWindow(bool startOnAccount = false)
    {
        _startOnAccount = startOnAccount;
        InitializeComponent();
        _settings.PropertyChanged += OnSettingsChanged;
        Closed += OnClosed;
        ApplyText();
        NavView.Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_sized)
        {
            _sized = true;
            AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "TrayIcon.ico"));
            var scale = NavView.XamlRoot.RasterizationScale;
            var width = (int)Math.Round(WindowWidth * scale);
            var height = (int)Math.Round(WindowHeight * scale);
            AppWindow.Resize(new SizeInt32(width, height));

            var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
            AppWindow.Move(new PointInt32(
                work.X + (work.Width - width) / 2,
                work.Y + (work.Height - height) / 2));
        }

        if (ContentFrame.Content == null)
        {
            NavView.SelectedItem = _startOnAccount ? AccountItem : GeneralItem;
        }
        TryShowUpgrade();
    }

    /// <summary>由 App 在「未登录 / 额度用尽」时把窗口切到对应页签。</summary>
    public void SelectAccount() => Select("account", AccountItem);
    public void SelectGeneral() => Select("general", GeneralItem);

    private bool _pendingUpgrade;

    /// <summary>额度用尽：切到套餐页并弹出 WinUI 升级对话框（对标 Mac 自动弹付费墙）。</summary>
    public void RequestUpgrade()
    {
        SelectGeneral();
        _pendingUpgrade = true;
        TryShowUpgrade();
    }

    private void TryShowUpgrade()
    {
        if (!_pendingUpgrade) return;
        // 窗口刚创建时 XamlRoot 可能还没就绪，留到 OnLoaded 再弹
        var root = ContentFrame.XamlRoot ?? (Content as UIElement)?.XamlRoot;
        if (root is null) return;
        _pendingUpgrade = false;
        _ = UpgradeDialog.ShowAsync(root);
    }

    private void Select(string tag, NavigationViewItem item)
    {
        // 搜索框有内容时 AccountItem 可能被过滤成 Collapsed，先清空再选中
        NavSearch.Text = string.Empty;
        ApplyFilter(string.Empty);
        NavView.SelectedItem = item;
        _selectedTag = tag;
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _settings.PropertyChanged -= OnSettingsChanged;
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSettings.Language) or nameof(AppSettings.IsPro))
        {
            ApplyText();
        }
    }

    private void ApplyText()
    {
        AccountItem.Content = Loc.T("Account");
        GeneralItem.Content = Loc.T("General");
        WidgetItem.Content = Loc.T("Widget");
        NotificationsItem.Content = Loc.T("Notifications");
        FocusItem.Content = Loc.T("Focus");
        ShortcutsItem.Content = Loc.T("Shortcuts");
        AboutItem.Content = Loc.T("About");
        NavSearch.PlaceholderText = Loc.T("Search");
        IdentityPlan.Text = _settings.IsPro ? "PRO" : "Free";
        Title = Loc.T(TitleKey(_selectedTag));
        ApplyFilter(NavSearch.Text);
    }

    private static string TitleKey(string tag) => tag switch
    {
        "account" => "Account",
        "widget" => "Widget",
        "notifications" => "Notifications",
        "focus" => "Focus",
        "shortcuts" => "Shortcuts",
        "about" => "About",
        _ => "General",
    };

    private void NavSearch_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
        {
            ApplyFilter(sender.Text);
        }
    }

    /// <summary>按英文 key 与当前语言标题同时匹配，空结果组连同分隔线一起隐藏（对标 Mac 侧栏搜索）。</summary>
    private void ApplyFilter(string? query)
    {
        var text = query?.Trim() ?? string.Empty;

        bool Match(NavigationViewItem item, string key)
        {
            var hit = text.Length == 0
                || key.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                || Loc.T(key).Contains(text, StringComparison.CurrentCultureIgnoreCase);
            item.Visibility = hit ? Visibility.Visible : Visibility.Collapsed;
            return hit;
        }

        var account = Match(AccountItem, "Account");
        var general = Match(GeneralItem, "General");
        var widget = Match(WidgetItem, "Widget");
        var notifications = Match(NotificationsItem, "Notifications");
        var focus = Match(FocusItem, "Focus");
        var shortcuts = Match(ShortcutsItem, "Shortcuts");
        var about = Match(AboutItem, "About");

        var middle = widget || notifications || focus;
        TopSeparator.Visibility = (account || general) && middle ? Visibility.Visible : Visibility.Collapsed;
        BottomSeparator.Visibility = middle && (shortcuts || about) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (ContentFrame == null || args.SelectedItem is not NavigationViewItem item || item.Tag is not string tag)
        {
            return;
        }

        _selectedTag = tag;
        Title = Loc.T(TitleKey(tag));

        var page = tag switch
        {
            "account" => typeof(AccountPage),
            "general" => typeof(GeneralPage),
            "widget" => typeof(WidgetPage),
            "notifications" => typeof(NotificationsPage),
            "focus" => typeof(FocusPage),
            "shortcuts" => typeof(ShortcutsPage),
            "about" => typeof(AboutPage),
            _ => null,
        };

        if (page != null && ContentFrame.CurrentSourcePageType != page)
        {
            ContentFrame.Navigate(page);
        }
    }
}
