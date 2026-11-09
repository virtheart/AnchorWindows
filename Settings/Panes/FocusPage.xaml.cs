using System;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AnchorWindows.Settings.Panes;

/// <summary>专注页（对标 Mac FocusPane）：背景音 / 小组件文本显示。</summary>
public sealed partial class FocusPage : Page
{
    private static readonly Color AccentColor = Color.FromArgb(255, 77, 184, 102);

    private readonly AppSettings _settings = AppSettings.Shared;
    private bool _loading;

    public FocusPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyText();
        _loading = true;
        SoundsToggle.IsOn = _settings.PlayFocusSound;
        DisplayFullTextToggle.IsOn = _settings.DisplayFullText;
        _loading = false;
        UpdateCards();
    }

    private void ApplyText()
    {
        TitleText.Text = Loc.T("Focus");

        FocusHeader.Text = Loc.T("Focus Mode");
        SoundsCard.Title = Loc.T("Sounds");
        TickingLabel.Text = Loc.T("Ticking");
        HeartLabel.Text = Loc.T("Heart Beat");
        BinauralLabel.Text = Loc.T("Binaural");
        RelaxLabel.Text = Loc.T("Relax Beat");
        FocusFooter.Text = Loc.T(
            "Works great for ADHD to boost productivity. Choose the noise or rhythm that helps you enter the flow state.");

        WidgetHeader.Text = Loc.T("Widget");
        DisplayFullTextCard.Title = Loc.T("Display full text in the widget");
        PreviewTitle.Text = Loc.T("Write blog post");
        PreviewMinutes.Text = Loc.T("25 min");
    }

    private void UpdateCards()
    {
        var enabled = _settings.PlayFocusSound;
        var selected = _settings.SoundIndex;
        StyleCard(TickingCard, selected == 0, enabled);
        StyleCard(HeartCard, selected == 1, enabled);
        StyleCard(BinauralCard, selected == 2, enabled);
        StyleCard(RelaxCard, selected == 3, enabled);
    }

    private static void StyleCard(Button card, bool selected, bool enabled)
    {
        var active = selected && enabled;
        card.Height = 72;
        card.Padding = new Thickness(0);
        card.CornerRadius = new CornerRadius(10);
        card.Background = new SolidColorBrush(active
            ? Color.FromArgb(30, AccentColor.R, AccentColor.G, AccentColor.B)
            : Color.FromArgb(10, 255, 255, 255));
        card.BorderBrush = new SolidColorBrush(active
            ? Color.FromArgb(165, AccentColor.R, AccentColor.G, AccentColor.B)
            : Color.FromArgb(26, 255, 255, 255));
        card.BorderThickness = new Thickness(1);
        card.Opacity = enabled ? 1 : 0.55;
        card.IsEnabled = enabled;
    }

    private void SoundsToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }
        _settings.PlayFocusSound = SoundsToggle.IsOn;
        UpdateCards();
    }

    private void SoundCard_Click(object sender, RoutedEventArgs e)
    {
        if (!_settings.PlayFocusSound || sender is not Button card || card.Tag is not string raw
            || !int.TryParse(raw, out var index))
        {
            return;
        }
        _settings.SoundIndex = Math.Clamp(index, 0, 3);
        UpdateCards();

        var asset = index switch
        {
            0 => SoundKind.Drag,
            1 => SoundKind.Pong,
            _ => SoundKind.Focus,
        };
        SoundService.Shared.Play(asset);
    }

    private void DisplayFullTextToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_loading)
        {
            _settings.DisplayFullText = DisplayFullTextToggle.IsOn;
        }
    }
}
