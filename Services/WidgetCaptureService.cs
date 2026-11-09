using System;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AnchorWindows.Services;

/// <summary>
/// Widget 毛玻璃的截屏源：按窗口矩形抓屏 → 8 DIP 级降采样 → 共享一张 WriteableBitmap。
/// 窗口自己带 WDA_EXCLUDEFROMCAPTURE，截不到自己，所以不会出现无限反馈。
/// </summary>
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
        var factor = Math.Max(2, (int)Math.Round(8 * ScreenCapture.DpiScale(_hwnd)));
        var hwnd = _hwnd;

        Task.Run(() =>
        {
            try
            {
                var frame = ScreenCapture.Capture(position.X, position.Y, size.Width, size.Height, factor);
                if (frame is not null)
                {
                    _dispatcher.TryEnqueue(() => Apply(frame));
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
