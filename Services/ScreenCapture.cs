using System;
using System.Runtime.InteropServices;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Windows.Graphics.DirectX;

namespace AnchorWindows.Services;

/// <summary>
/// 屏幕取景（GDI BitBlt）。WinUI 3 的 SystemBackdropElement 无法任意裁剪、且在
/// 虚拟机里会退化成纯色，所以毛玻璃统一走「截屏 → 降采样 → 拉伸回原尺寸」：
/// 窗口自己标记 WDA_EXCLUDEFROMCAPTURE，截屏不会拍到自己，也就不会形成反馈回环。
/// </summary>
public static class ScreenCapture
{
    public const uint WdaExcludeFromCapture = 0x00000011;

    private const int Srccopy = 0x00CC0020;
    private const uint DibRgbColors = 0;

    public sealed class Frame
    {
        public int Width { get; init; }
        public int Height { get; init; }

        /// <summary>BGRA8，自上而下。</summary>
        public byte[] Bgra { get; init; } = Array.Empty<byte>();
    }

    public static double DpiScale(nint hwnd)
    {
        var dpi = GetDpiForWindow(hwnd);
        return dpi <= 0 ? 1.0 : dpi / 96.0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;

        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    /// <summary>截取窗口当前所在的屏幕矩形（物理像素），降采样到 1/factor。</summary>
    public static Frame? CaptureWindow(nint hwnd, int downsample, out RectInfo info)
    {
        info = default;
        if (!GetWindowRect(hwnd, out var rect) || rect.Width <= 0 || rect.Height <= 0)
        {
            return null;
        }
        info = new RectInfo(rect.Left, rect.Top, rect.Width, rect.Height);
        return Capture(rect.Left, rect.Top, rect.Width, rect.Height, downsample);
    }

    public readonly struct RectInfo
    {
        public RectInfo(int left, int top, int width, int height)
        {
            Left = left;
            Top = top;
            Width = width;
            Height = height;
        }

        public int Left { get; }
        public int Top { get; }
        public int Width { get; }
        public int Height { get; }
    }

    /// <summary>
    /// 抓取虚拟屏幕上的矩形（物理像素坐标）。downsample 为块平均的边长倍数。
    /// </summary>
    public static Frame? Capture(int x, int y, int width, int height, int downsample)
    {
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        var factor = Math.Max(1, downsample);
        var outWidth = Math.Max(1, width / factor);
        var outHeight = Math.Max(1, height / factor);

        nint screenDc = 0;
        nint memDc = 0;
        nint bitmap = 0;
        nint oldBitmap = 0;
        try
        {
            screenDc = GetDC(0);
            if (screenDc == 0)
            {
                return null;
            }
            memDc = CreateCompatibleDC(screenDc);
            bitmap = CreateCompatibleBitmap(screenDc, width, height);
            if (memDc == 0 || bitmap == 0)
            {
                return null;
            }
            oldBitmap = SelectObject(memDc, bitmap);
            if (!BitBlt(memDc, 0, 0, width, height, screenDc, x, y, Srccopy))
            {
                return null;
            }

            var info = new BitmapInfo
            {
                bmiHeader = new BitmapInfoHeader
                {
                    biSize = (uint)Marshal.SizeOf<BitmapInfoHeader>(),
                    biWidth = width,
                    biHeight = -height, // 负高度 = 自上而下
                    biPlanes = 1,
                    biBitCount = 32,
                    biCompression = 0,
                },
            };

            var raw = new byte[width * height * 4];
            var handle = GCHandle.Alloc(raw, GCHandleType.Pinned);
            try
            {
                if (GetDIBits(memDc, bitmap, 0, (uint)height, handle.AddrOfPinnedObject(), ref info, DibRgbColors) == 0)
                {
                    return null;
                }
            }
            finally
            {
                handle.Free();
            }

            return Downsample(raw, width, height, outWidth, outHeight, factor);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (memDc != 0)
            {
                if (oldBitmap != 0)
                {
                    SelectObject(memDc, oldBitmap);
                }
                if (bitmap != 0)
                {
                    DeleteObject(bitmap);
                }
                DeleteDC(memDc);
            }
            if (screenDc != 0)
            {
                ReleaseDC(0, screenDc);
            }
        }
    }

    /// <summary>
    /// 真高斯模糊（Win2D）。降采样拉伸只是块平均，放大后是「融化」的马赛克而不是雾；
    /// 全屏提醒这种大面积背景必须用高斯核。失败时退回原帧，保证提醒仍能显示。
    /// </summary>
    public static Frame GaussianBlur(Frame frame, double sigma)
    {
        try
        {
            var device = CanvasDevice.GetSharedDevice();
            using var source = CanvasBitmap.CreateFromBytes(device, frame.Bgra,
                frame.Width, frame.Height, DirectXPixelFormat.B8G8R8A8UIntNormalized);
            var effect = new GaussianBlurEffect
            {
                Source = source,
                BlurAmount = (float)sigma,
                Optimization = EffectOptimization.Balanced,
                BorderMode = EffectBorderMode.Hard,
            };
            using var target = new CanvasRenderTarget(device, frame.Width, frame.Height, 96);
            using (var session = target.CreateDrawingSession())
            {
                session.DrawImage(effect);
            }
            return new Frame { Width = frame.Width, Height = frame.Height, Bgra = target.GetPixelBytes() };
        }
        catch
        {
            return frame;
        }
    }

    /// <summary>块平均降采样；同时把 alpha 抹成 255（BitBlt 出来通常是 0）。</summary>
    private static Frame Downsample(byte[] source, int width, int height, int outWidth, int outHeight, int factor)
    {
        var target = new byte[outWidth * outHeight * 4];
        var index = 0;
        for (var oy = 0; oy < outHeight; oy++)
        {
            var sy0 = oy * factor;
            for (var ox = 0; ox < outWidth; ox++)
            {
                var sx0 = ox * factor;
                long b = 0, g = 0, r = 0, n = 0;
                for (var sy = sy0; sy < sy0 + factor && sy < height; sy++)
                {
                    var rowBase = sy * width * 4;
                    for (var sx = sx0; sx < sx0 + factor && sx < width; sx++)
                    {
                        var p = rowBase + sx * 4;
                        b += source[p];
                        g += source[p + 1];
                        r += source[p + 2];
                        n++;
                    }
                }
                if (n == 0)
                {
                    n = 1;
                }
                target[index] = (byte)(b / n);
                target[index + 1] = (byte)(g / n);
                target[index + 2] = (byte)(r / n);
                target[index + 3] = 255;
                index += 4;
            }
        }
        return new Frame { Width = outWidth, Height = outHeight, Bgra = target };
    }

    public static void ExcludeFromCapture(nint hwnd) =>
        SetWindowDisplayAffinity(hwnd, WdaExcludeFromCapture);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader bmiHeader;
        public uint bmiColors;
    }

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint hwnd, nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint dc);

    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleBitmap(nint dc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint dc, nint obj);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(nint obj);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint dc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BitBlt(nint destDc, int x, int y, int width, int height,
        nint sourceDc, int sourceX, int sourceY, int rop);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines,
        nint bits, ref BitmapInfo info, uint usage);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hwnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowDisplayAffinity(nint hwnd, uint affinity);
}
