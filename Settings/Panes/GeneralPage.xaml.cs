using System;
using AnchorWindows.DesignSystem;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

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
    }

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
        PlanHint.Text = Loc.T("Local demo build: a real in-app purchase needs App Store Connect products and code signing.");
    }

    private void UpdatePlan()
    {
        PlanCard.Title = _settings.IsPro
            ? Loc.T("PRO unlocked")
            : Loc.T("Free version — up to %lld reminders", DMDesign.FreeTimerLimit);
        GetProButton.Visibility = _settings.IsPro ? Visibility.Collapsed : Visibility.Visible;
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

    private void GetProButton_Click(object sender, RoutedEventArgs e)
    {
        _settings.IsPro = true;
        UpdatePlan();
    }
}
