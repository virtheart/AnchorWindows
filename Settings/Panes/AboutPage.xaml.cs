using System;
using System.ComponentModel;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel;

namespace AnchorWindows.Settings.Panes;

/// <summary>关于页（对标 Mac AboutPane）：App 信息 / 支持与反馈。</summary>
public sealed partial class AboutPage : Page
{
    private readonly AppSettings _settings = AppSettings.Shared;

    public AboutPage()
    {
        InitializeComponent();
        _settings.PropertyChanged += OnSettingsChanged;
        Unloaded += OnUnloaded;
        ApplyText();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _settings.PropertyChanged -= OnSettingsChanged;
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.Language))
        {
            ApplyText();
        }
        else if (e.PropertyName == nameof(AppSettings.IsPro))
        {
            PlanBadge.Text = _settings.IsPro ? "PRO" : "FREE";
        }
    }

    private void ApplyText()
    {
        TitleText.Text = Loc.T("About");
        PlanBadge.Text = _settings.IsPro ? "PRO" : "FREE";
        VersionText.Text = Loc.T("Version %@", AppVersion());
        CopyrightText.Text = Loc.T("© 2026 Anchor. All Rights Reserved.");

        SupportHeader.Text = Loc.T("Support");
        WebsiteCard.Title = Loc.T("Website");
        WebsiteButton.Content = Loc.T("Visit our Website");
        FeedbackCard.Title = Loc.T("Feedback");
        FeedbackButton.Content = Loc.T("App Review");
        ContactCard.Title = Loc.T("Contact");
        ContactButton.Content = Loc.T("Contact us");
        SupportFooter.Text = Loc.T("We're a small team, and your support helps us grow. Enjoying the app? Leave a review and share your feedback or ideas by email.");
    }

    private static string AppVersion()
    {
        try
        {
            var version = Package.Current.Id.Version;
            // 与 Mac 的 CFBundleShortVersionString（1.0）保持一致，Build 为 0 时不显示。
            return version.Build == 0
                ? $"{version.Major}.{version.Minor}"
                : $"{version.Major}.{version.Minor}.{version.Build}";
        }
        catch
        {
            return "1.0";
        }
    }

    private async void WebsiteButton_Click(object sender, RoutedEventArgs e)
    {
        await Windows.System.Launcher.LaunchUriAsync(new Uri(AppLinks.Website));
    }

    private async void FeedbackButton_Click(object sender, RoutedEventArgs e)
    {
        await Windows.System.Launcher.LaunchUriAsync(new Uri(AppLinks.Website));
    }

    private async void ContactButton_Click(object sender, RoutedEventArgs e)
    {
        await Windows.System.Launcher.LaunchUriAsync(new Uri("mailto:" + AppLinks.SupportEmail));
    }
}
