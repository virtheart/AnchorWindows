using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnchorWindows.Services;
using Microsoft.Win32;

namespace AnchorWindows.Settings;

public enum ScreenTarget
{
    AllScreens = 0,
    ActiveScreen = 1,
    ScreenUnderMouse = 2,
}

public enum WidgetEffect
{
    FrozenBlur = 0,
    LiquidGlass = 1,
}

public enum WidgetPosition
{
    Top = 0,
    Bottom = 1,
    Custom = 2,
}

public enum FocusSound
{
    Ticking = 0,
    HeartBeat = 1,
    Binaural = 2,
    RelaxBeat = 3,
}

public sealed class FastShortcut
{
    public int Id { get; set; }
    public int Minutes { get; set; }
    public HotKeyBinding? Binding { get; set; }

    public static List<FastShortcut> Defaults() => new()
    {
        new FastShortcut { Id = 0, Minutes = 5 },
        new FastShortcut { Id = 1, Minutes = 10 },
        new FastShortcut { Id = 2, Minutes = 15 },
        new FastShortcut { Id = 3, Minutes = 25 },
    };
}

/// <summary>
/// 设置总表（对标 Mac AppSettings），全部字段持久化到 settings.json。
/// 每个 setter 落盘并广播变更；显隐 / 布局 / 热键另有专用回调。
/// </summary>
public sealed class AppSettings : INotifyPropertyChanged
{
    // 必须声明在 Shared 之前：静态字段按文本顺序初始化，
    // 否则单例构造里的 Load() 会拿到 null 选项（丢字符串枚举）。
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Shared { get; } = new();

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValue = "AnchorWindows";
    // Windows records per-entry enable/disable state here; a 0x03 first byte keeps
    // the Run value ignored even though it exists.
    private const string StartupApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    private readonly string _path;
    private bool _loading;
    private readonly List<PropertyChangedEventHandler> _handlers = new();

    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? LayoutChanged;
    public event Action? VisibilityChanged;
    public event Action? HotKeysChanged;

    private AppSettings()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnchorWindows");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "settings.json");
        Load();
    }

    // ---- 显隐 / 行为 ----
    private bool _alwaysOnDesktop = true;
    public bool AlwaysOnDesktop { get => _alwaysOnDesktop; set { if (Set(ref _alwaysOnDesktop, value)) { Save(); VisibilityChanged?.Invoke(); } } }

    private bool _hideInFullscreen;
    public bool HideInFullscreen { get => _hideInFullscreen; set { if (Set(ref _hideInFullscreen, value)) { Save(); VisibilityChanged?.Invoke(); } } }

    private bool _collapseOnFocusLoss = true;
    public bool CollapseOnFocusLoss { get => _collapseOnFocusLoss; set { if (Set(ref _collapseOnFocusLoss, value)) Save(); } }

    private bool _displayFullText;
    public bool DisplayFullText { get => _displayFullText; set { if (Set(ref _displayFullText, value)) Save(); } }

    private bool _playNotificationSound = true;
    public bool PlayNotificationSound { get => _playNotificationSound; set { if (Set(ref _playNotificationSound, value)) Save(); } }

    private bool _playFocusSound;
    public bool PlayFocusSound { get => _playFocusSound; set { if (Set(ref _playFocusSound, value)) Save(); } }

    private bool _playDragSound = true;
    public bool PlayDragSound { get => _playDragSound; set { if (Set(ref _playDragSound, value)) Save(); } }

    private bool _hapticFeedback = true;
    public bool HapticFeedback { get => _hapticFeedback; set { if (Set(ref _hapticFeedback, value)) Save(); } }

    private int _soundIndex;
    public int SoundIndex { get => _soundIndex; set { if (Set(ref _soundIndex, value)) Save(); } }

    private bool _isPro;
    public bool IsPro { get => _isPro; set { if (Set(ref _isPro, value)) Save(); } }

    private int _notificationStyle = 1;
    public int NotificationStyle { get => _notificationStyle; set { if (Set(ref _notificationStyle, value)) Save(); } }

    private bool _autoCloseNotification;
    public bool AutoCloseNotification { get => _autoCloseNotification; set { if (Set(ref _autoCloseNotification, value)) Save(); } }

    private ScreenTarget _screenTarget = ScreenTarget.AllScreens;
    public ScreenTarget ScreenTarget { get => _screenTarget; set { if (Set(ref _screenTarget, value)) Save(); } }

    private bool _launchAtLogin;
    public bool LaunchAtLogin
    {
        get => _launchAtLogin;
        set
        {
            if (Set(ref _launchAtLogin, value))
            {
                Save();
                ApplyLaunchAtLogin(value);
            }
        }
    }

    private WidgetEffect _widgetEffect = WidgetEffect.LiquidGlass;
    public WidgetEffect WidgetEffect { get => _widgetEffect; set { if (Set(ref _widgetEffect, value)) Save(); } }

    private WidgetPosition _widgetPosition = WidgetPosition.Custom;
    public WidgetPosition WidgetPosition { get => _widgetPosition; set { if (Set(ref _widgetPosition, value)) { Save(); LayoutChanged?.Invoke(); } } }

    private double _widgetSize = 1.0;
    public double WidgetSize { get => _widgetSize; set { if (Set(ref _widgetSize, value)) Save(); } }

    private string _monitorName = string.Empty;
    public string MonitorName { get => _monitorName; set { if (Set(ref _monitorName, value ?? string.Empty)) { Save(); LayoutChanged?.Invoke(); } } }

    private int _defaultCreationType;
    public int DefaultCreationType { get => _defaultCreationType; set { if (Set(ref _defaultCreationType, value)) Save(); } }

    private bool _menuBarMode;
    public bool MenuBarMode { get => _menuBarMode; set { if (Set(ref _menuBarMode, value)) { Save(); VisibilityChanged?.Invoke(); } } }

    private HotKeyBinding _openWidgetHotKey = HotKeyBinding.DefaultOpenWidget;
    public HotKeyBinding OpenWidgetHotKey { get => _openWidgetHotKey; set { if (Set(ref _openWidgetHotKey, value)) { Save(); HotKeysChanged?.Invoke(); } } }

    private HotKeyBinding? _cancelLastReminderHotKey;
    public HotKeyBinding? CancelLastReminderHotKey { get => _cancelLastReminderHotKey; set { if (Set(ref _cancelLastReminderHotKey, value)) { Save(); HotKeysChanged?.Invoke(); } } }

    private List<FastShortcut> _fastShortcuts = FastShortcut.Defaults();
    public List<FastShortcut> FastShortcuts { get => _fastShortcuts; set { if (Set(ref _fastShortcuts, value ?? FastShortcut.Defaults())) Save(); } }

    private bool _animateTray = true;
    public bool AnimateTray { get => _animateTray; set { if (Set(ref _animateTray, value)) Save(); } }

    private AppLanguage _language = AppLanguage.System;
    public AppLanguage Language
    {
        get => _language;
        set
        {
            if (Set(ref _language, value))
            {
                Loc.Language = value;
                Save();
            }
        }
    }

    /// <summary>快速计时列表是可变对象：改分钟数 / 快捷键后调用一次落盘并重注册热键。</summary>
    public void SaveFastShortcuts()
    {
        Save();
        OnPropertyChanged(nameof(FastShortcuts));
        HotKeysChanged?.Invoke();
    }

    // ---- 派生 ----
    public bool UsesBlurScreenNotification => NotificationStyle == 1;

    /// <summary>「声音与触感」总开关：任一子项关闭即显示为关。</summary>
    public bool AudioHapticsEnabled
    {
        get => PlayDragSound && HapticFeedback;
        set
        {
            PlayDragSound = value;
            HapticFeedback = value;
            OnPropertyChanged(nameof(AudioHapticsEnabled));
        }
    }

    // ---- 持久化 ----
    private sealed class Data
    {
        public bool AlwaysOnDesktop { get; set; } = true;
        public bool HideInFullscreen { get; set; }
        public bool CollapseOnFocusLoss { get; set; } = true;
        public bool DisplayFullText { get; set; }
        public bool PlayNotificationSound { get; set; } = true;
        public bool PlayFocusSound { get; set; }
        public bool PlayDragSound { get; set; } = true;
        public bool HapticFeedback { get; set; } = true;
        public int SoundIndex { get; set; }
        public bool IsPro { get; set; }
        public int NotificationStyle { get; set; } = 1;
        public bool AutoCloseNotification { get; set; }
        public ScreenTarget ScreenTarget { get; set; } = ScreenTarget.AllScreens;
        public bool LaunchAtLogin { get; set; }
        public WidgetEffect WidgetEffect { get; set; } = WidgetEffect.LiquidGlass;
        public WidgetPosition WidgetPosition { get; set; } = WidgetPosition.Custom;
        public double WidgetSize { get; set; } = 1.0;
        public string MonitorName { get; set; } = string.Empty;
        public int DefaultCreationType { get; set; }
        public bool MenuBarMode { get; set; }
        public HotKeyBinding OpenWidgetHotKey { get; set; } = HotKeyBinding.DefaultOpenWidget;
        public HotKeyBinding? CancelLastReminderHotKey { get; set; }
        public List<FastShortcut>? FastShortcuts { get; set; }
        public bool AnimateTray { get; set; } = true;
        public AppLanguage Language { get; set; } = AppLanguage.System;
    }

    private void Load()
    {
        _loading = true;
        try
        {
            if (File.Exists(_path))
            {
                var data = JsonSerializer.Deserialize<Data>(File.ReadAllText(_path), JsonOptions);
                if (data != null)
                {
                    _alwaysOnDesktop = data.AlwaysOnDesktop;
                    _hideInFullscreen = data.HideInFullscreen;
                    _collapseOnFocusLoss = data.CollapseOnFocusLoss;
                    _displayFullText = data.DisplayFullText;
                    _playNotificationSound = data.PlayNotificationSound;
                    _playFocusSound = data.PlayFocusSound;
                    _playDragSound = data.PlayDragSound;
                    _hapticFeedback = data.HapticFeedback;
                    _soundIndex = data.SoundIndex;
                    _isPro = data.IsPro;
                    _notificationStyle = data.NotificationStyle;
                    _autoCloseNotification = data.AutoCloseNotification;
                    _screenTarget = data.ScreenTarget;
                    _widgetEffect = data.WidgetEffect;
                    _widgetPosition = data.WidgetPosition;
                    _widgetSize = data.WidgetSize;
                    _monitorName = data.MonitorName ?? string.Empty;
                    _defaultCreationType = data.DefaultCreationType;
                    _menuBarMode = data.MenuBarMode;
                    _openWidgetHotKey = data.OpenWidgetHotKey ?? HotKeyBinding.DefaultOpenWidget;
                    _cancelLastReminderHotKey = data.CancelLastReminderHotKey;
                    _fastShortcuts = data.FastShortcuts is { Count: 4 } ? data.FastShortcuts : FastShortcut.Defaults();
                    _animateTray = data.AnimateTray;
                    _language = data.Language;
                }
            }
        }
        catch (Exception ex)
        {
            // 存档损坏时用默认值继续，不影响启动。
            App.Log($"settings load failed: {ex}");
        }
        finally
        {
            _loading = false;
        }

        Loc.Language = _language;
        _launchAtLogin = ReadLaunchAtLogin();
    }

    private void Save()
    {
        if (_loading)
        {
            return;
        }
        try
        {
            var data = new Data
            {
                AlwaysOnDesktop = _alwaysOnDesktop,
                HideInFullscreen = _hideInFullscreen,
                CollapseOnFocusLoss = _collapseOnFocusLoss,
                DisplayFullText = _displayFullText,
                PlayNotificationSound = _playNotificationSound,
                PlayFocusSound = _playFocusSound,
                PlayDragSound = _playDragSound,
                HapticFeedback = _hapticFeedback,
                SoundIndex = _soundIndex,
                IsPro = _isPro,
                NotificationStyle = _notificationStyle,
                AutoCloseNotification = _autoCloseNotification,
                ScreenTarget = _screenTarget,
                LaunchAtLogin = _launchAtLogin,
                WidgetEffect = _widgetEffect,
                WidgetPosition = _widgetPosition,
                WidgetSize = _widgetSize,
                MonitorName = _monitorName,
                DefaultCreationType = _defaultCreationType,
                MenuBarMode = _menuBarMode,
                OpenWidgetHotKey = _openWidgetHotKey,
                CancelLastReminderHotKey = _cancelLastReminderHotKey,
                FastShortcuts = _fastShortcuts,
                AnimateTray = _animateTray,
                Language = _language,
            };
            File.WriteAllText(_path, JsonSerializer.Serialize(data, JsonOptions));
        }
        catch (Exception ex)
        {
            App.Log($"settings save failed: {ex}");
        }
    }

    private bool Set<T>(ref T field, T value, [System.Runtime.CompilerServices.CallerMemberName] string name = "")
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }
        field = value;
        OnPropertyChanged(name);
        return true;
    }

    private void OnPropertyChanged(string name)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    // ---- 开机启动（HKCU Run） ----
    private static bool ReadLaunchAtLogin()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            var raw = key?.GetValue(RunValue) as string;
            if (string.IsNullOrEmpty(raw))
            {
                return false;
            }

            // The Run entry stores the executable path at the time it was enabled.
            // After switching install layout (MSIX -> installer, or a moved folder)
            // that path points at a dead WindowsApps / old directory, so the toggle
            // still reads "on" while startup silently does nothing. Rewrite it.
            var registered = raw.Trim().Trim('"');
            var current = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(current)
                && !string.Equals(registered, current, StringComparison.OrdinalIgnoreCase))
            {
                ApplyLaunchAtLogin(true);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void ApplyLaunchAtLogin(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (key == null)
            {
                return;
            }
            if (enable)
            {
                var exe = Environment.ProcessPath ?? System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(exe))
                {
                    key.SetValue(RunValue, $"\u0022{exe}\u0022");
                    MarkStartupApproved();
                }
            }
            else
            {
                key.DeleteValue(RunValue, throwOnMissingValue: false);
            }
        }
        catch
        {
        }
    }

    /// <summary>
    /// Windows keeps a separate enable flag per startup entry. Without clearing it
    /// the Run value can exist while the entry stays disabled in Task Manager /
    /// Settings → Startup, which looks like "the toggle does nothing".
    /// </summary>
    private static void MarkStartupApproved()
    {
        try
        {
            using var approved = Registry.CurrentUser.CreateSubKey(StartupApprovedKey);
            approved?.SetValue(
                RunValue,
                new byte[] { 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 },
                RegistryValueKind.Binary);
        }
        catch
        {
        }
    }
}
