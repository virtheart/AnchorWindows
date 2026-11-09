using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI.Xaml;
using Windows.UI;
using Windows.UI.Composition;
using WinRT;
using WinRT.Interop;

namespace AnchorWindows.Services;

/// <summary>
/// 逐像素透明窗口的三件套（已在 AnchorProbe 验证）：
/// 1) DWM blur-behind 空区域开启 per-pixel alpha；
/// 2) OS 合成器给 XAML island 挂透明 SystemBackdrop，去掉默认底色；
/// 3) 子类化 WndProc，用黑刷擦除窗口背景，避免 resize/首帧闪白。
/// 虚拟机里 Acrylic/Mica 会退化成纯色，所以玻璃另走截屏方案（见 GlassSurface）。
/// </summary>
public sealed class TransparentWindow : IDisposable
{
    private const int WmPaint = 0x000F;
    private const int WmEraseBkgnd = 0x0014;

    private delegate IntPtr SubclassProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, nuint id, IntPtr data);

    private readonly IntPtr _hwnd;
    private readonly SubclassProc _subclass;
    private bool _disposed;

    private TransparentWindow(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _subclass = WndProc;
    }

    public static TransparentWindow Apply(Window window, bool fillBlack = true)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        var helper = new TransparentWindow(hwnd);

        var region = CreateRectRgn(-2, -2, -1, -1);
        var blur = new DwmBlurBehind
        {
            dwFlags = 0x1 | 0x2,
            fEnable = true,
            hRgnBlur = region,
        };
        DwmEnableBlurBehindWindow(hwnd, blur);
        DeleteObject(region);

        var compositor = OsCompositor.Get();
        var transparent = compositor.CreateColorBrush(Color.FromArgb(0, 255, 255, 255));
        window.As<Microsoft.UI.Composition.ICompositionSupportsSystemBackdrop>().SystemBackdrop = transparent;

        if (fillBlack)
        {
            SetWindowSubclass(hwnd, helper._subclass, 1, IntPtr.Zero);
        }
        return helper;
    }

    private IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, nuint id, IntPtr data)
    {
        if (msg is WmPaint or WmEraseBkgnd)
        {
            if (msg == WmPaint)
            {
                var hdc = BeginPaint(hwnd, out var ps);
                if (hdc != IntPtr.Zero)
                {
                    FillRect(hdc, ref ps.rcPaint, GetStockObject(BlackBrush));
                    EndPaint(hwnd, ref ps);
                }
                return new IntPtr(1);
            }
            return new IntPtr(1);
        }
        return DefSubclassProc(hwnd, msg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }
        _disposed = true;
        // 窗口销毁后子类化句柄随之失效，这里只阻断回调引用，避免被 GC 回收的委托留在系统里。
        RemoveWindowSubclass(_hwnd, _subclass, 1);
    }

    private const int BlackBrush = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct DwmBlurBehind
    {
        public uint dwFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fEnable;
        public IntPtr hRgnBlur;
        [MarshalAs(UnmanagedType.Bool)] public bool fTransitionOnMaximized;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintStruct
    {
        public IntPtr hdc;
        [MarshalAs(UnmanagedType.Bool)] public bool fErase;
        public Rect rcPaint;
        [MarshalAs(UnmanagedType.Bool)] public bool fRestore;
        [MarshalAs(UnmanagedType.Bool)] public bool fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] rgbReserved;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmEnableBlurBehindWindow(IntPtr hwnd, DwmBlurBehind blurBehind);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc callback, nuint id, IntPtr data);

    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc callback, nuint id);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hwnd, out PaintStruct ps);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hwnd, ref PaintStruct ps);

    [DllImport("user32.dll")]
    private static extern int FillRect(IntPtr hdc, ref Rect rect, IntPtr brush);

    [DllImport("gdi32.dll")]
    private static extern IntPtr GetStockObject(int index);
}

/// <summary>
/// 给没有 DispatcherQueue 的线程创建 OS 级合成器（SystemBackdrop 需要 Windows.UI.Composition）。
/// </summary>
internal static class OsCompositor
{
    private static Compositor? _compositor;
    private static Windows.System.DispatcherQueueController? _controller;

    public static Compositor Get()
    {
        if (_compositor != null)
        {
            return _compositor;
        }

        if (Windows.System.DispatcherQueue.GetForCurrentThread() == null)
        {
            var options = new DispatcherQueueOptions
            {
                dwSize = Marshal.SizeOf<DispatcherQueueOptions>(),
                threadType = 2,
                apartmentType = 2,
            };
            CreateDispatcherQueueController(options, out var raw);
            _controller = Windows.System.DispatcherQueueController.FromAbi(raw);
        }

        _compositor = new Compositor();
        return _compositor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispatcherQueueOptions
    {
        public int dwSize;
        public int threadType;
        public int apartmentType;
    }

    [DllImport("coremessaging.dll", EntryPoint = "CreateDispatcherQueueController")]
    private static extern IntPtr CreateDispatcherQueueController(DispatcherQueueOptions options, out IntPtr controller);
}
