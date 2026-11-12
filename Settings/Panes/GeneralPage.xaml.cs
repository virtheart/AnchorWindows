using System;
using AnchorWindows.DesignSystem;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace AnchorWindows.Settings.Panes;

/// <summary>通用页（对标 Mac GeneralPane）：语言 / 启动 / 菜单栏模式 / 套餐。</summary>
public sealed partial class GeneralPage : Page
{
    private readonly AppSettings _settings = AppSettings.Shared;
    private bool _loading;

    public GeneralPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += (_, _) => Entitlements.Shared.Changed -= OnEntitlementsChanged;
        Entitlements.Shared.Changed += OnEntitlementsChanged;
    }

    private void OnEntitlementsChanged() => DispatcherQueue.TryEnqueue(UpdatePlan);

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyText();
        _loading = true;
        LanguageCombo.SelectedIndex = (int)_settings.Language;
        LaunchToggle.IsOn = await StartupTaskService.IsEnabledAsync();
        MenuBarToggle.IsOn = _settings.MenuBarMode;
        _loading = false;
        UpdatePlan();
    }

    private void ApplyText()
    {
        TitleText.Text = Loc.T("General");

        LanguageCard.Title = Loc.T("Language");
        ((ComboBoxItem)LanguageCombo.Items[0]).Content = Loc.T("Follow System");
        ((ComboBoxItem)LanguageCombo.Items[1]).Content = "English";
        ((ComboBoxItem)LanguageCombo.Items[2]).Content = "简体中文";

        StartupHeader.Text = Loc.T("Startup");
        LaunchCard.Title = Loc.T("Launch at Login");
        MenuBarCard.Title = Loc.T("Menu Bar Mode");
        MenuBarCard.Description = Loc.T("Hide the widget from your desktop and open it using a shortcut whenever needed.");

        PlanHeader.Text = Loc.T("Plan");
        GetProButton.Content = Loc.T("Get PRO");
        PlanHint.Text = Loc.T("Free accounts can create 5 reminders per day. PRO is tied to your Anchor account; upgrade on our website.");
    }

    private void UpdatePlan()
    {
        var e = Entitlements.Shared;
        PlanCard.Title = e.IsPro
            ? Loc.T("PRO unlocked")
            : Loc.T("Free — 5 new reminders per day");
        PlanCard.Description = e.IsPro
            ? Loc.T("Unlimited reminders every day.")
            : Loc.T("%lld of %lld creations left today", e.Remaining ?? 0, e.DailyLimit);
        GetProButton.Visibility = e.IsPro ? Visibility.Collapsed : Visibility.Visible;
    }

    private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }
        _settings.Language = (AppLanguage)Math.Clamp(LanguageCombo.SelectedIndex, 0, 2);
        ApplyText();
        UpdatePlan();
    }

    private async void LaunchToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        var desired = LaunchToggle.IsOn;
        var applied = await StartupTaskService.SetEnabledAsync(desired);
        if (!applied)
        {
            // Revert when Windows (or the user's policy) refused the change.
            _loading = true;
            LaunchToggle.IsOn = !desired;
            _loading = false;
            return;
        }

        _settings.LaunchAtLogin = LaunchToggle.IsOn;
    }

    private void MenuBarToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            _settings.MenuBarMode = MenuBarToggle.IsOn;
        }
    }

    /// <summary>套餐由服务端账号决定，客户端不再提供本地一键解锁；引导到官网开通。</summary>
    private async void GetProButton_Click(object sender, RoutedEventArgs e)
    {
        var baseUri = AccountService.Shared.BaseUri;
        if (baseUri is null) return;
        await Launcher.LaunchUriAsync(new Uri(baseUri, "features"));
    }
}
