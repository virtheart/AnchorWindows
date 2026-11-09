using System;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AnchorWindows.Settings.Panes;

/// <summary>通知页（对标 Mac NotificationsPane）：通知样式 / 声音 / 全屏提醒。</summary>
public sealed partial class NotificationsPage : Page
{
    private readonly AppSettings _settings = AppSettings.Shared;
    private bool _loading;

    public NotificationsPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyText();
        _loading = true;
        StyleCombo.SelectedIndex = _settings.UsesBlurScreenNotification ? 0 : 1;
        SoundToggle.IsOn = _settings.PlayNotificationSound;
        AutoCloseToggle.IsOn = _settings.AutoCloseNotification;
        AppearanceCombo.SelectedIndex = (int)_settings.FullScreenAppearance;
        ShowOnCombo.SelectedIndex = (int)_settings.ScreenTarget;
        _loading = false;
        UpdateSoundButton();
    }

    private void ApplyText()
    {
        TitleText.Text = Loc.T("Notifications");

        StyleHeader.Text = Loc.T("Notifications Style");
        StyleCard.Title = Loc.T("Notifications Style");
        ((ComboBoxItem)StyleCombo.Items[0]).Content = Loc.T("Blur Screen");
        ((ComboBoxItem)StyleCombo.Items[1]).Content = Loc.T("Regular");
        StyleFooter.Text = Loc.T(
            "Experience a sleek, consistent notification display that works even when Focus mode is enabled and notifications are restricted.");

        SoundHeader.Text = Loc.T("Sound");
        SoundCard.Title = Loc.T("Custom Sound");

        FullScreenHeader.Text = Loc.T("Full Screen");
        AutoCloseCard.Title = Loc.T("Auto-close after 10 sec");
        AppearanceCard.Title = Loc.T("Appearance");
        ((ComboBoxItem)AppearanceCombo.Items[0]).Content = Loc.T("Auto");
        ((ComboBoxItem)AppearanceCombo.Items[1]).Content = Loc.T("Dark");
        ((ComboBoxItem)AppearanceCombo.Items[2]).Content = Loc.T("Light");
        ShowOnCard.Title = Loc.T("Show On");
        ((ComboBoxItem)ShowOnCombo.Items[0]).Content = Loc.T("All Screens");
        ((ComboBoxItem)ShowOnCombo.Items[1]).Content = Loc.T("Active Screen");
        ((ComboBoxItem)ShowOnCombo.Items[2]).Content = Loc.T("Screen Under Mouse");
        FullScreenFooter.Text = Loc.T(
            "Auto follows the system appearance; Dark and Light stay fixed.");
    }

    private void UpdateSoundButton()
    {
        PlaySoundButton.IsEnabled = _settings.PlayNotificationSound;
    }

    private void StyleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }
        // 界面 0 = Blur Screen（内部 1）/ 1 = Regular（内部 0）
        _settings.NotificationStyle = StyleCombo.SelectedIndex == 0 ? 1 : 0;
    }

    private void SoundToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            _settings.PlayNotificationSound = SoundToggle.IsOn;
            UpdateSoundButton();
        }
    }

    private void PlaySoundButton_Click(object sender, RoutedEventArgs e)
    {
        if (_settings.PlayNotificationSound)
        {
            SoundService.Shared.Play(SoundKind.Notification);
        }
    }

    private void AutoCloseToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            _settings.AutoCloseNotification = AutoCloseToggle.IsOn;
        }
    }

    private void AppearanceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
        {
            _settings.FullScreenAppearance = (FullScreenAppearance)Math.Clamp(AppearanceCombo.SelectedIndex, 0, 2);
        }
    }

    private void ShowOnCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
        {
            _settings.ScreenTarget = (ScreenTarget)Math.Clamp(ShowOnCombo.SelectedIndex, 0, 2);
        }
    }
}
