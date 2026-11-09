using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using AnchorWindows.DesignSystem;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace AnchorWindows.Settings.Panes;

/// <summary>快捷键页（对标 Mac ShortcutsPane）：录制全局快捷键 / 快捷计时分钟数。</summary>
public sealed partial class ShortcutsPage : Page
{
    private readonly AppSettings _settings = AppSettings.Shared;
    private string? _recording;
    private bool _loading;

    public ShortcutsPage()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyText();
        _loading = true;
        var boxes = new[] { FastMinutes0, FastMinutes1, FastMinutes2, FastMinutes3 };
        for (var i = 0; i < boxes.Length; i++)
        {
            boxes[i].Text = _settings.FastShortcuts[i].Minutes.ToString();
        }
        _loading = false;
        RefreshButtons();
        _settings.PropertyChanged += OnSettingsChanged;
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
            RefreshButtons();
        }
    }

    private void ApplyText()
    {
        TitleText.Text = Loc.T("Shortcuts");

        GeneralHeader.Text = Loc.T("General Shortcuts");
        OpenWidgetCard.Title = Loc.T("Open Widget");
        CancelLastCard.Title = Loc.T("Cancel Last Reminder");
        GeneralFooter.Text = Loc.T("Click the button to start recording the shortcut.");

        FastHeader.Text = Loc.T("Fast Shortcuts");
        var fastTitle = Loc.T("min timer");
        FastCard0.Title = fastTitle;
        FastCard1.Title = fastTitle;
        FastCard2.Title = fastTitle;
        FastCard3.Title = fastTitle;
        FastFooter.Text = Loc.T("Shortcuts for quickly creating reminders with a selected time.");
    }

    // ------------------------------------------------------------------ 录制

    private void HotKeyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tag)
        {
            return;
        }

        if (_recording == tag)
        {
            // 再次点击同一按钮相当于结束录制。
            EndRecording(tag, null, apply: false);
            return;
        }

        _recording = tag;
        RefreshButtons();
        Focus(FocusState.Programmatic);
    }

    private void Page_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_recording is not { } tag)
        {
            return;
        }

        e.Handled = true;

        if (e.Key == VirtualKey.Escape)
        {
            EndRecording(tag, null, apply: false);
            return;
        }

        if (e.Key is VirtualKey.Back or VirtualKey.Delete)
        {
            EndRecording(tag, null, apply: true);
            return;
        }

        if (IsModifierKey(e.Key))
        {
            return;
        }

        var modifiers = CurrentModifiers();
        var vk = (int)e.Key;
        if (vk <= 0)
        {
            return;
        }

        // 单键只接受功能键，其余必须带至少一个修饰键（避免误吞普通输入）。
        var isFunctionKey = vk is >= 0x70 and <= 0x87;
        if (modifiers == 0 && !isFunctionKey)
        {
            return;
        }

        EndRecording(tag, new HotKeyBinding { Vk = vk, Modifiers = modifiers }, apply: true);
    }

    private void EndRecording(string tag, HotKeyBinding? binding, bool apply)
    {
        _recording = null;

        if (apply)
        {
            if (tag == "open")
            {
                // 主快捷键不可为空：清空时保留一个 Vk=0 的空绑定。
                _settings.OpenWidgetHotKey = binding ?? new HotKeyBinding { Vk = 0 };
            }
            else if (tag == "cancel")
            {
                _settings.CancelLastReminderHotKey = binding;
            }
            else if (tag.StartsWith("fast", StringComparison.Ordinal)
                && int.TryParse(tag.AsSpan(4), out var index)
                && index >= 0 && index < _settings.FastShortcuts.Count)
            {
                _settings.FastShortcuts[index].Binding = binding;
                _settings.SaveFastShortcuts();
            }
        }

        RefreshButtons();
    }

    private void RefreshButtons()
    {
        SetButton(OpenWidgetButton, _settings.OpenWidgetHotKey);
        SetButton(CancelLastButton, _settings.CancelLastReminderHotKey);
        SetButton(FastButton0, BindingAt(0));
        SetButton(FastButton1, BindingAt(1));
        SetButton(FastButton2, BindingAt(2));
        SetButton(FastButton3, BindingAt(3));
    }

    private HotKeyBinding? BindingAt(int index) =>
        index < _settings.FastShortcuts.Count ? _settings.FastShortcuts[index].Binding : null;

    private void SetButton(Button button, HotKeyBinding? binding)
    {
        var tag = button.Tag as string ?? string.Empty;
        var recording = _recording == tag;
        button.IsEnabled = !recording;
        button.Content = recording
            ? Loc.T("Press keys…")
            : string.IsNullOrEmpty(binding?.DisplayText) ? Loc.T("Not set") : binding.DisplayText;
    }

    // ------------------------------------------------------------------ 分钟数

    private void FastMinutes_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox box)
        {
            CommitMinutes(box);
        }
    }

    private void FastMinutes_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter && sender is TextBox box)
        {
            CommitMinutes(box);
            Focus(FocusState.Programmatic);
            e.Handled = true;
        }
    }

    private void CommitMinutes(TextBox box)
    {
        if (_loading || box.Tag is not string raw || !int.TryParse(raw, out var index))
        {
            return;
        }
        if (index < 0 || index >= _settings.FastShortcuts.Count)
        {
            return;
        }

        var minutes = int.TryParse(box.Text.Trim(), out var parsed)
            ? Math.Clamp(parsed, 1, DMDesign.MaxManualMinutes)
            : _settings.FastShortcuts[index].Minutes;
        box.Text = minutes.ToString();
        if (_settings.FastShortcuts[index].Minutes != minutes)
        {
            _settings.FastShortcuts[index].Minutes = minutes;
            _settings.SaveFastShortcuts();
        }
    }

    // ------------------------------------------------------------------ 修饰键

    private static bool IsModifierKey(VirtualKey key) => key is
        VirtualKey.Control or VirtualKey.Menu or VirtualKey.Shift
        or VirtualKey.LeftWindows or VirtualKey.RightWindows;

    private static int CurrentModifiers()
    {
        var modifiers = 0;
        if (Down(VkControl)) modifiers |= HotKeyBinding.ModControl;
        if (Down(VkMenu)) modifiers |= HotKeyBinding.ModAlt;
        if (Down(VkShift)) modifiers |= HotKeyBinding.ModShift;
        if (Down(VkLWin) || Down(VkRWin)) modifiers |= HotKeyBinding.ModWin;
        return modifiers;
    }

    private static bool Down(int vk) => (GetKeyState(vk) & 0x8000) != 0;

    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int vk);
}
