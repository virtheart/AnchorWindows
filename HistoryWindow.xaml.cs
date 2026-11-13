using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using AnchorWindows.Model;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;

namespace AnchorWindows;

/// <summary>
/// History 窗口（对标 Mac HistoryWindowView）：标题 + All/Tasks/Reminders 筛选 +
/// 搜索框 + 列表 / 空状态。列表项按完成时间倒序，含模式图标、标题、日期与时长。
/// </summary>
public sealed partial class HistoryWindow : Window
{
    private enum Filter
    {
        All,
        Tasks,
        Reminders,
    }

    private const int WindowWidth = 560;
    private const int WindowHeight = 460;

    private readonly TimerManager _timers = TimerManager.Shared;
    private readonly AppSettings _settings = AppSettings.Shared;
    private Filter _filter = Filter.All;
    private bool _loading;
    private bool _sized;

    public HistoryWindow()
    {
        InitializeComponent();
        _settings.PropertyChanged += OnSettingsChanged;
        _timers.Changed += OnTimersChanged;
        Entitlements.Shared.Changed += OnEntitlementsChanged;

        Root.Loaded += OnRootLoaded;
        Closed += OnClosed;

        ApplyLocalizedText();
        RefreshList();
    }

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        if (_sized)
        {
            return;
        }
        _sized = true;

        AppWindow.SetIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "TrayIcon.ico"));
        var scale = Root.XamlRoot.RasterizationScale;
        var width = (int)Math.Round(WindowWidth * scale);
        var height = (int)Math.Round(WindowHeight * scale);
        AppWindow.Resize(new SizeInt32(width, height));

        var work = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        AppWindow.Move(new PointInt32(
            work.X + (work.Width - width) / 2,
            work.Y + (work.Height - height) / 2));
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _settings.PropertyChanged -= OnSettingsChanged;
        _timers.Changed -= OnTimersChanged;
        Entitlements.Shared.Changed -= OnEntitlementsChanged;
    }

    private void OnTimersChanged() => RefreshList();

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(AppSettings.Language))
        {
            ApplyLocalizedText();
            RefreshList();
        }
    }

    private void ApplyLocalizedText()
    {
        Title = Loc.T("History");
        TitleText.Text = Loc.T("History");
        AllFilter.Content = Loc.T("All History");
        TasksFilter.Content = Loc.T("Tasks");
        RemindersFilter.Content = Loc.T("Reminders");
        SearchBox.PlaceholderText = Loc.T("Search...");
        ToolTipService.SetToolTip(ClearButton, Loc.T("Clear History"));
        GateTitle.Text = Loc.T("History is a PRO feature");
        GateHint.Text = Loc.T("Upgrade to keep every completed reminder and task, and sync it across Mac and Windows.");
        GateUpgradeButton.Content = Loc.T("Upgrade to PRO");
        UpdateFilterVisuals();
    }

    private void OnEntitlementsChanged() => DispatcherQueue.TryEnqueue(RefreshList);

    private void GateUpgradeButton_Click(object sender, RoutedEventArgs e)
    {
        if (Root.XamlRoot is not null) _ = UpgradeDialog.ShowAsync(Root.XamlRoot);
    }

    private void UpdateFilterVisuals()
    {
        _loading = true;
        AllFilter.IsChecked = _filter == Filter.All;
        TasksFilter.IsChecked = _filter == Filter.Tasks;
        RemindersFilter.IsChecked = _filter == Filter.Reminders;
        _loading = false;
    }

    private void Filter_Click(object sender, RoutedEventArgs e)
    {
        if (_loading)
        {
            return;
        }
        _filter = ReferenceEquals(sender, TasksFilter)
            ? Filter.Tasks
            : ReferenceEquals(sender, RemindersFilter)
                ? Filter.Reminders
                : Filter.All;
        UpdateFilterVisuals();
        RefreshList();
    }

    private void SearchBox_TextChanged(object sender, TextChangedEventArgs e) => RefreshList();

    private async void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (_timers.History.Count == 0 || Root.XamlRoot is null)
        {
            return;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            Title = Loc.T("Clear all history?"),
            Content = Loc.T("This cannot be undone."),
            PrimaryButtonText = Loc.T("Clear All"),
            CloseButtonText = Loc.T("Cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
        {
            _timers.ClearHistory();
        }
    }

    private void RefreshList()
    {
        if (ListPanel is null)
        {
            return;
        }

        // 历史记录是 PRO 功能：免费用户只看升级引导，不展示任何已完成记录
        var unlocked = Entitlements.Shared.HistoryUnlocked;
        GatePanel.Visibility = unlocked ? Visibility.Collapsed : Visibility.Visible;
        ListScroller.Visibility = unlocked ? Visibility.Visible : Visibility.Collapsed;
        if (!unlocked)
        {
            EmptyState.Visibility = Visibility.Collapsed;
            ClearButton.IsEnabled = false;
            return;
        }

        ListPanel.Children.Clear();
        var query = SearchBox?.Text?.Trim() ?? string.Empty;
        var items = _timers.History.Where(item =>
        {
            var modeOk = _filter switch
            {
                Filter.Tasks => item.Mode == TimerMode.Task,
                Filter.Reminders => item.Mode == TimerMode.Reminder,
                _ => true,
            };
            var textOk = query.Length == 0
                || item.DisplayTitle.Contains(query, StringComparison.CurrentCultureIgnoreCase);
            return modeOk && textOk;
        }).ToList();

        var empty = items.Count == 0;
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ListScroller.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        if (empty)
        {
            EmptyTitle.Text = Loc.T(_filter switch
            {
                Filter.Tasks => "No tasks",
                Filter.Reminders => "No reminders",
                _ => "No timers",
            });
            EmptyHint.Text = Loc.T("All your timers will appear here");
        }

        ClearButton.IsEnabled = _timers.History.Count > 0;

        foreach (var item in items)
        {
            ListPanel.Children.Add(BuildRow(item));
        }
    }

    private FrameworkElement BuildRow(TimerReminder item)
    {
        var hover = new SolidColorBrush(Color.FromArgb(0, 128, 128, 128));
        var normal = new SolidColorBrush(Colors.Transparent);
        var row = new Border
        {
            Padding = new Thickness(12, 8, 12, 8),
            CornerRadius = new CornerRadius(9),
            Background = normal,
        };
        row.PointerEntered += (_, _) => row.Background = hover;
        row.PointerExited += (_, _) => row.Background = normal;

        var grid = new Grid { ColumnSpacing = 10 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var icon = new FontIcon
        {
            FontSize = 14,
            Glyph = item.Mode == TimerMode.Task ? "\uE73E" : "\uE823",
            VerticalAlignment = VerticalAlignment.Center,
            Width = 18,
            Foreground = new SolidColorBrush(Color.FromArgb(170, 160, 160, 160)),
        };
        grid.Children.Add(icon);

        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = item.DisplayTitle,
            FontSize = 13,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        var when = (item.CompletedAt ?? item.CreatedAt).ToLocalTime();
        text.Children.Add(new TextBlock
        {
            Text = when.ToString("d", CultureInfo.CurrentCulture),
            FontSize = 11,
            Foreground = new SolidColorBrush(Color.FromArgb(150, 160, 160, 160)),
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var duration = new TextBlock
        {
            Text = TimerReminder.MmSs(item.Duration),
            FontSize = 12,
            FontFamily = new FontFamily("Consolas"),
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromArgb(150, 160, 160, 160)),
        };
        Grid.SetColumn(duration, 2);
        grid.Children.Add(duration);

        row.Child = grid;
        return row;
    }
}
