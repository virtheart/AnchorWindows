using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace AnchorWindows.Services;

public readonly record struct MonitorArea(
    string DeviceName, int Left, int Top, int Width, int Height, bool IsPrimary)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
    public int CenterX => Left + Width / 2;
    public int CenterY => Top + Height / 2;

    /// <summary>显示设置里给用户看的短名（\\.\DISPLAY1 → DISPLAY1）。</summary>
    public string ShortName
    {
        get
        {
            var name = DeviceName;
            var slash = name.LastIndexOf('\\');
            return slash >= 0 ? name[(slash + 1)..] : name;
        }
    }
}

/// <summary>
/// 多屏工作区（已排除任务栏）。Mac 用 NSScreen.visibleFrame，这边用 MONITORINFO.rcWork。
/// </summary>
public static class Monitors
{
    public static IReadOnlyList<MonitorArea> All() => Enumerate(workArea: true);

    /// <summary>整块屏幕（含任务栏区域）；全屏提醒铺满时用这个，而不是工作区。</summary>
    public static IReadOnlyList<MonitorArea> AllFull() => Enumerate(workArea: false);

    public static MonitorArea Primary() => Pick(All());

    public static MonitorArea PrimaryFull() => Pick(AllFull());

    private static MonitorArea Pick(IReadOnlyList<MonitorArea> monitors)
    {
        foreach (var monitor in monitors)
        {
            if (monitor.IsPrimary)
            {
                return monitor;
            }
        }
        return monitors.Count > 0
            ? monitors[0]
            : new MonitorArea(string.Empty, 0, 0, 1512, 950, true);
    }

    private static IReadOnlyList<MonitorArea> Enumerate(bool workArea)
    {
        var list = new List<MonitorArea>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (monitor, _, _, _) =>
        {
            var info = MonitorInfoEx.Create();
            if (GetMonitorInfo(monitor, ref info))
            {
                var rect = workArea ? info.rcWork : info.rcMonitor;
                list.Add(new MonitorArea(info.szDevice, rect.Left, rect.Top,
                    rect.Right - rect.Left, rect.Bottom - rect.Top,
                    (info.dwFlags & MonitorInfoPrimary) != 0));
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>窗口所在整屏（含任务栏区域），全屏提醒用。</summary>
    public static MonitorArea FullForWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            var handle = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            var info = MonitorInfoEx.Create();
            if (GetMonitorInfo(handle, ref info))
            {
                var rect = info.rcMonitor;
                return new MonitorArea(info.szDevice, rect.Left, rect.Top,
                    rect.Right - rect.Left, rect.Bottom - rect.Top,
                    (info.dwFlags & MonitorInfoPrimary) != 0);
            }
        }
        return PrimaryFull();
    }

    /// <summary>某个屏幕坐标点所在的整屏。</summary>
    public static MonitorArea FullForPoint(int x, int y)
    {
        var info = MonitorInfoEx.Create();
        if (GetMonitorInfo(MonitorFromPoint(new NativePoint { X = x, Y = y }, 0), ref info))
        {
            var rect = info.rcMonitor;
            return new MonitorArea(info.szDevice, rect.Left, rect.Top,
                rect.Right - rect.Left, rect.Bottom - rect.Top,
                (info.dwFlags & MonitorInfoPrimary) != 0);
        }
        return PrimaryFull();
    }

    /// <summary>鼠标所在整屏。</summary>
    public static MonitorArea FullUnderCursor() =>
        GetCursorPos(out var point) ? FullForPoint(point.X, point.Y) : PrimaryFull();

    /// <summary>窗口当前所在屏；窗口还没创建时退回主屏。</summary>
    public static MonitorArea ForWindow(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            var handle = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
            var info = MonitorInfoEx.Create();
            if (GetMonitorInfo(handle, ref info))
            {
                var work = info.rcWork;
                return new MonitorArea(info.szDevice, work.Left, work.Top,
                    work.Right - work.Left, work.Bottom - work.Top,
                    (info.dwFlags & MonitorInfoPrimary) != 0);
            }
        }
        return Primary();
    }

    /// <summary>按设置里的 MonitorName 找屏；找不到 / 为空就用主屏。</summary>
    public static MonitorArea Find(string? deviceName, IntPtr fallbackWindow)
    {
        if (!string.IsNullOrEmpty(deviceName))
        {
            foreach (var monitor in All())
            {
                if (string.Equals(monitor.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(monitor.ShortName, deviceName, StringComparison.OrdinalIgnoreCase))
                {
                    return monitor;
                }
            }
        }
        return ForWindow(fallbackWindow);
    }

    private const uint MonitorDefaultToNearest = 2;
    private const uint MonitorInfoPrimary = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    private delegate bool MonitorEnumProc(IntPtr monitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfoEx
    {
        public int cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;

        public static MonitorInfoEx Create() => new()
        {
            cbSize = Marshal.SizeOf<MonitorInfoEx>(),
            szDevice = string.Empty,
        };
    }

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc callback, IntPtr data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfoEx info);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(NativePoint point, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);
}
