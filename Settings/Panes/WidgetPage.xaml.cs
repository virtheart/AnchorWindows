using System;
using System.Linq;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace AnchorWindows.Settings.Panes;

/// <summary>小组件页（对标 Mac WidgetPane）：显隐 / 布局 / 声触反馈。</summary>
public sealed partial class WidgetPage : Page
{
    private readonly AppSettings _settings = AppSettings.Shared;
    private bool _loading;

    public WidgetPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyText();
        _loading = true;

        HideFullscreenToggle.IsOn = _settings.HideInFullscreen;
        AlwaysOnDesktopToggle.IsOn = _settings.AlwaysOnDesktop;
        AnimateTrayToggle.IsOn = _settings.AnimateTray;
        DefaultTypeCombo.SelectedIndex = Math.Clamp(_settings.DefaultCreationType, 0, 1);
        EffectCombo.SelectedIndex = (int)_settings.WidgetEffect;
        PositionCombo.SelectedIndex = (int)_settings.WidgetPosition;
        SizeSlider.Value = Math.Clamp(_settings.WidgetSize, 0.8, 1.2);
        AudioToggle.IsOn = _settings.AudioHapticsEnabled;

        BuildMonitorList();
        _loading = false;
    }

    private void BuildMonitorList()
    {
        MonitorCombo.Items.Clear();
        var monitors = Monitors.All();
        var selected = -1;
        for (var i = 0; i < monitors.Count; i++)
        {
            var monitor = monitors[i];
            MonitorCombo.Items.Add(new ComboBoxItem { Content = monitor.ShortName, Tag = monitor.DeviceName });
            if (string.Equals(monitor.DeviceName, _settings.MonitorName, StringComparison.OrdinalIgnoreCase))
            {
                selected = i;
            }
        }

        if (MonitorCombo.Items.Count == 0)
        {
            MonitorCombo.Items.Add(new ComboBoxItem
            {
                Content = "Main Display",
                Tag = string.Empty,
            });
            selected = 0;
        }
        else if (selected < 0)
        {
            selected = monitors.ToList().FindIndex(m => m.IsPrimary);
            if (selected < 0)
            {
                selected = 0;
            }
        }

        MonitorCombo.SelectedIndex = selected;
    }

    private void ApplyText()
    {
        TitleText.Text = Loc.T("Widget");

        WidgetHeader.Text = Loc.T("Widget");
        HideFullscreenCard.Title = Loc.T("Hide in Fullscreen");
        AlwaysOnDesktopCard.Title = Loc.T("Always on Desktop");
        AnimateTrayCard.Title = Loc.T("Animate Tray");

        LayoutHeader.Text = Loc.T("Layout");
        DefaultTypeCard.Title = Loc.T("Default Type");
        ((ComboBoxItem)DefaultTypeCombo.Items[0]).Content = Loc.T("Reminder");
        ((ComboBoxItem)DefaultTypeCombo.Items[1]).Content = Loc.T("Task");
        EffectCard.Title = Loc.T("Widget Effect");
        ((ComboBoxItem)EffectCombo.Items[0]).Content = Loc.T("Frozen Blur");
        ((ComboBoxItem)EffectCombo.Items[1]).Content = Loc.T("Liquid Glass");
        MonitorCard.Title = Loc.T("Monitor");
        PositionCard.Title = Loc.T("Position");
        ((ComboBoxItem)PositionCombo.Items[0]).Content = Loc.T("Top");
        ((ComboBoxItem)PositionCombo.Items[1]).Content = Loc.T("Bottom");
        ((ComboBoxItem)PositionCombo.Items[2]).Content = Loc.T("Custom");
        SizeCard.Title = Loc.T("Size");
        SmallLabel.Text = Loc.T("Small");
        LargeLabel.Text = Loc.T("Large");

        AudioCard.Title = Loc.T("Audio-Haptic Experiences");
        AudioCard.Description = Loc.T("Adds tactile feedback on newer MacBook trackpads and sound while stretching the widget.");
    }

    private void HideFullscreenToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            _settings.HideInFullscreen = HideFullscreenToggle.IsOn;
        }
    }

    private void AlwaysOnDesktopToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            _settings.AlwaysOnDesktop = AlwaysOnDesktopToggle.IsOn;
        }
    }

    private void AnimateTrayToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            _settings.AnimateTray = AnimateTrayToggle.IsOn;
        }
    }

    private void DefaultTypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
        {
            _settings.DefaultCreationType = Math.Clamp(DefaultTypeCombo.SelectedIndex, 0, 1);
        }
    }

    private void EffectCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
        {
            _settings.WidgetEffect = (WidgetEffect)Math.Clamp(EffectCombo.SelectedIndex, 0, 1);
        }
    }

    private void MonitorCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || MonitorCombo.SelectedItem is not ComboBoxItem item)
        {
            return;
        }
        _settings.MonitorName = item.Tag as string ?? string.Empty;
    }

    private void PositionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading)
        {
            _settings.WidgetPosition = (WidgetPosition)Math.Clamp(PositionCombo.SelectedIndex, 0, 2);
        }
    }

    private void SizeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_loading)
        {
            _settings.WidgetSize = Math.Round(e.NewValue, 2);
        }
    }

    private void AudioToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            _settings.AudioHapticsEnabled = AudioToggle.IsOn;
        }
    }
}
