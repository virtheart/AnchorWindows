using System;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using AnchorWindows.DesignSystem;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Effects;
using Windows.Graphics.DirectX;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AnchorWindows.Services;

// 所有玻璃共用一帧高斯模糊与材质调色；WDA_EXCLUDEFROMCAPTURE 避免捕获自身。
public sealed class WidgetCaptureService : IDisposable
{
    private readonly AppWindow _window;
    private readonly nint _hwnd;
    private readonly DispatcherQueue _dispatcher;
    private DispatcherQueueTimer? _timer;
    private bool _busy;
    private bool _disposed;

    public WriteableBitmap? Bitmap { get; private set; }
    public event Action? Updated;

    public WidgetCaptureService(AppWindow window, nint hwnd)
    {
        _window = window;
        _hwnd = hwnd;
        _dispatcher = DispatcherQueue.GetForCurrentThread();
    }

    /// <summary>按 90ms 节奏持续刷新；Frozen Blur 只抓一次所以不调这里。</summary>
    public void Start(int intervalMs = 90)
    {
        _timer?.Stop();
        _timer = _dispatcher.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(intervalMs);
        _timer.IsRepeating = true;
        _timer.Tick += (_, _) => Snapshot();
        _timer.Start();
        Snapshot();
    }

    public void Stop()
    {
        _timer?.Stop();
        _timer = null;
    }

    /// <summary>抓一帧（异步 BitBlt，回到 UI 线程写像素）。</summary>
    public void Snapshot()
    {
        if (_busy || _disposed)
        {
            return;
        }
        _busy = true;

        var position = _window.Position;
        var size = _window.Size;
        var dpiScale = ScreenCapture.DpiScale(_hwnd);
        var factor = Math.Max(1, (int)Math.Round(4 * dpiScale));

        Task.Run(() =>
        {
            try
            {
                var frame = ScreenCapture.Capture(position.X, position.Y, size.Width, size.Height, factor);
                if (frame is not null)
                {
                    var material = RenderMaterial(frame, DMDesign.GlassBlurRadius * dpiScale / factor);
                    _dispatcher.TryEnqueue(() => Apply(material));
                }
                else
                {
                    _busy = false;
                }
            }
            catch
            {
                _busy = false;
            }
        });
    }

    private static ScreenCapture.Frame RenderMaterial(ScreenCapture.Frame frame, double blurRadius)
    {
        var device = CanvasDevice.GetSharedDevice();
        using var source = CanvasBitmap.CreateFromBytes(device, frame.Bgra,
            frame.Width, frame.Height, DirectXPixelFormat.B8G8R8A8UIntNormalized);
        using var blur = new GaussianBlurEffect
        {
            Source = source,
            BlurAmount = (float)blurRadius,
            BorderMode = EffectBorderMode.Hard,
        };
        var saturation = (float)DMDesign.GlassBackdropSaturation;
        var gain = (float)DMDesign.GlassBackdropGain;
        var offset = (float)DMDesign.GlassBackdropOffset;
        var r = (1 - saturation) * 0.2126f;
        var g = (1 - saturation) * 0.7152f;
        var b = (1 - saturation) * 0.0722f;
        using var material = new ColorMatrixEffect
        {
            Source = blur,
            ColorMatrix = new()
            {
                M11 = gain * (r + saturation), M12 = gain * r, M13 = gain * r,
                M21 = gain * g, M22 = gain * (g + saturation), M23 = gain * g,
                M31 = gain * b, M32 = gain * b, M33 = gain * (b + saturation),
                M44 = 1, M51 = offset, M52 = offset, M53 = offset,
            },
        };
        using var target = new CanvasRenderTarget(device, frame.Width, frame.Height, 96);
        using (var session = target.CreateDrawingSession())
        {
            session.DrawImage(material);
        }
        return new ScreenCapture.Frame
        {
            Width = frame.Width, Height = frame.Height, Bgra = target.GetPixelBytes(),
        };
    }

    private void Apply(ScreenCapture.Frame frame)
    {
        try
        {
            if (_disposed)
            {
                return;
            }
            if (Bitmap is null || Bitmap.PixelWidth != frame.Width || Bitmap.PixelHeight != frame.Height)
            {
                Bitmap = new WriteableBitmap(frame.Width, frame.Height);
            }
            using (var stream = Bitmap.PixelBuffer.AsStream())
            {
                stream.Position = 0;
                stream.Write(frame.Bgra, 0, frame.Bgra.Length);
            }
            Bitmap.Invalidate();
            Updated?.Invoke();
        }
        catch
        {
        }
        finally
        {
            _busy = false;
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}
