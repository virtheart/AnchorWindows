using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Serialization;
using AnchorWindows.Settings;

namespace AnchorWindows.Services;

/// <summary>
/// 全局快捷键（对标 Mac HotKeyBinding）。Mac 用 Carbon 的 keyCode + 修饰位，
/// Windows 这边换成 RegisterHotKey 的虚拟键码 + MOD_* 位，存档结构保持
/// 「一个键码 + 一个修饰位掩码」，切换编辑器时只翻译显示文本。
/// </summary>
public sealed class HotKeyBinding : IEquatable<HotKeyBinding>
{
    public const int ModAlt = 0x0001;
    public const int ModControl = 0x0002;
    public const int ModShift = 0x0004;
    public const int ModWin = 0x0008;

    /// <summary>虚拟键码（VK_*）。0 表示未绑定。</summary>
    public int Vk { get; set; }

    /// <summary>MOD_ALT / MOD_CONTROL / MOD_SHIFT / MOD_WIN 的位掩码。</summary>
    public int Modifiers { get; set; }

    /// <summary>Mac 默认 ⌥⌘A；Windows 习惯用 Ctrl+Alt+A。</summary>
    public static HotKeyBinding DefaultOpenWidget => new() { Vk = 0x41, Modifiers = ModControl | ModAlt };

    [JsonIgnore]
    public bool IsEmpty => Vk == 0;

    [JsonIgnore]
    public string DisplayText
    {
        get
        {
            if (IsEmpty)
            {
                return string.Empty;
            }

            var sb = new StringBuilder();
            if ((Modifiers & ModControl) != 0) sb.Append("Ctrl+");
            if ((Modifiers & ModAlt) != 0) sb.Append("Alt+");
            if ((Modifiers & ModShift) != 0) sb.Append("Shift+");
            if ((Modifiers & ModWin) != 0) sb.Append("Win+");
            sb.Append(KeyName(Vk));
            return sb.ToString();
        }
    }

    public HotKeyBinding Clone() => new() { Vk = Vk, Modifiers = Modifiers };

    public bool Equals(HotKeyBinding? other) =>
        other is not null && other.Vk == Vk && other.Modifiers == Modifiers;

    public override bool Equals(object? obj) => Equals(obj as HotKeyBinding);

    public override int GetHashCode() => HashCode.Combine(Vk, Modifiers);

    public override string ToString() => DisplayText;

    public static string KeyName(int vk) => vk switch
    {
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),          // 0-9
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),          // A-Z
        >= 0x70 and <= 0x87 => "F" + (vk - 0x6F),              // F1-F24
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => "Enter",
        0x1B => "Esc",
        0x20 => "Space",
        0x21 => "PageUp",
        0x22 => "PageDown",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "Left",
        0x26 => "Up",
        0x27 => "Right",
        0x28 => "Down",
        0x2D => "Insert",
        0x2E => "Delete",
        0xBA => ";",
        0xBB => "=",
        0xBC => ",",
        0xBD => "-",
        0xBE => ".",
        0xBF => "/",
        0xC0 => "`",
        0xDB => "[",
        0xDC => "\\",
        0xDD => "]",
        0xDE => "'",
        _ => "Key" + vk,
    };
}

/// <summary>
/// 全局热键注册（对标 Mac GlobalHotKey）。用 HWND_MESSAGE 的纯消息窗口接
/// WM_HOTKEY，id 与 Mac 对齐：1 = 唤出浮窗，2 = 取消上一条提醒，3+i = 快捷时长。
/// </summary>
public sealed class HotKeyService : IDisposable
{
    private const int WmHotKey = 0x0312;
    private const int ModNoRepeat = 0x4000;
    private static readonly nint HwndMessage = new(-3);

    public const int IdOpenWidget = 1;
    public const int IdCancelLast = 2;
    public const int IdFastBase = 3;

    private delegate nint WndProcDelegate(nint hwnd, uint msg, nint wParam, nint lParam);

    private readonly AppSettings _settings;
    private readonly Dictionary<int, Action> _actions = new();
    private readonly HashSet<int> _registered = new();
    private readonly WndProcDelegate _proc;
    private nint _hwnd;

    public event Action? OpenWidgetRequested;
    public event Action? CancelLastRequested;
    public event Action<int>? FastShortcutRequested;

    public HotKeyService(AppSettings settings)
    {
        _settings = settings;
        _proc = StaticWndProc;
        CreateSink();
        _settings.HotKeysChanged += Apply;
        Apply();
    }

    /// <summary>重新按当前设置注册全部热键；被别的程序占用时静默跳过。</summary>
    public void Apply()
    {
        UnregisterAll();
        Register(IdOpenWidget, _settings.OpenWidgetHotKey, () => OpenWidgetRequested?.Invoke());
        Register(IdCancelLast, _settings.CancelLastReminderHotKey, () => CancelLastRequested?.Invoke());
        foreach (var shortcut in _settings.FastShortcuts)
        {
            var minutes = shortcut.Minutes;
            Register(IdFastBase + shortcut.Id, shortcut.Binding, () => FastShortcutRequested?.Invoke(minutes));
        }
    }

    private void Register(int id, HotKeyBinding? binding, Action action)
    {
        if (_hwnd == 0 || binding is null || binding.IsEmpty)
        {
            return;
        }

        var modifiers = binding.Modifiers | ModNoRepeat;
        if (RegisterHotKey(_hwnd, id, modifiers, (uint)binding.Vk))
        {
            _registered.Add(id);
            _actions[id] = action;
        }
    }

    private void UnregisterAll()
    {
        foreach (var id in _registered)
        {
            UnregisterHotKey(_hwnd, id);
        }
        _registered.Clear();
        _actions.Clear();
    }

    private void CreateSink()
    {
        var className = "AnchorWindows.HotKeySink." + Environment.ProcessId;
        var wc = new WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
            hInstance = GetModuleHandle(null),
            lpszClassName = className,
        };
        RegisterClassEx(ref wc);
        _hwnd = CreateWindowEx(0, className, string.Empty, 0, 0, 0, 0, 0, HwndMessage, 0, wc.hInstance, 0);
    }

    private nint StaticWndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == WmHotKey && _actions.TryGetValue((int)wParam, out var action))
        {
            action();
            return 0;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        UnregisterAll();
        _settings.HotKeysChanged -= Apply;
        if (_hwnd != 0)
        {
            DestroyWindow(_hwnd);
            _hwnd = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
        public nint lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public nint hInstance;
        public nint hIcon;
        public nint hCursor;
        public nint hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public nint hIconSm;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClassEx wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateWindowEx(int exStyle, string className, string windowName,
        int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);

    [DllImport("user32.dll")]
    private static extern nint DefWindowProc(nint hwnd, uint msg, nint wParam, nint lParam);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint hwnd, int id, int modifiers, uint vk);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint hwnd, int id);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(nint hwnd);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern nint GetModuleHandle(string? moduleName);
}
