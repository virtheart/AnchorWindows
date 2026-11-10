using System;
using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace AnchorWindows.Controls;

/// <summary>
/// 唯一一种玻璃表面：后面铺一张「截屏降采样图」，上面叠 tint / overlay / 1pt 描边，
/// 再用 Composition 的几何裁剪切出圆角或骨头形状。
///
/// 为什么不用系统材质：虚拟机和不少机器上 Acrylic/Mica 会退化成一整片纯色，
/// 而 SystemBackdropElement 又无法任意裁剪。截屏毛玻璃在两种环境下观感一致，
/// 也是 Mac 端 NSVisualEffectView 的等价做法。
/// </summary>
public sealed class GlassSurface : Grid
{
    private readonly Grid _host = new();
    private readonly Image _image = new();
    private readonly TranslateTransform _imageTransform = new();
    private readonly Border _tint = new();
    private readonly Border _overlay = new();
    private readonly Path _stroke = new();
    private CompositionGeometricClip? _clip;
    private double _lastWidth = -1;
    private double _lastHeight = -1;
    private double _lastPinch = -1;
    private string? _clipKey;
    private string? _lastClipKey;
    private bool _shadowApplied;

    public double Pinch { get; private set; }
    public bool UseBone { get; set; } = true;
    public bool ShowStroke { get; set; } = true;
    public Color StrokeColor { get; set; } = Color.FromArgb(41, 255, 255, 255);
    public double StrokeThickness { get; set; } = 1;

    /// <summary>非骨头形状的圆角半径；&lt; 0 时用 h/2（胶囊）。关闭按钮 13、时间气泡 5。</summary>
    public double CornerRadiusOverride { get; set; } = -1;

    /// <summary>任意形状的 Composition 裁剪（悬停气泡的「圆角矩形 + 三角尾」）。</summary>
    public Func<double, double, Compositor, CompositionGeometry>? CustomClip { get; set; }

    /// <summary>形状参数签名：尺寸不变但尾巴方向变了时也要重算裁剪。</summary>
    public string? ClipKey
    {
        get => _clipKey;
        set
        {
            if (_clipKey == value)
            {
                return;
            }
            _clipKey = value;
            ApplyClip();
        }
    }

    public GlassSurface()
    {
        IsHitTestVisible = false;
        _host.IsHitTestVisible = false;
        Children.Add(_host);

        _image.Stretch = Stretch.Fill;
        _image.HorizontalAlignment = HorizontalAlignment.Left;
        _image.VerticalAlignment = VerticalAlignment.Top;
        _image.IsHitTestVisible = false;
        _image.RenderTransform = _imageTransform;
        _host.Children.Add(_image);

        _tint.Background = new SolidColorBrush(Color.FromArgb(99, 8, 8, 8));
        _tint.Child = null;
        _host.Children.Add(_tint);

        _overlay.Background = new SolidColorBrush(Color.FromArgb(0, 255, 255, 255));
        _host.Children.Add(_overlay);

        _stroke.Stroke = new SolidColorBrush(StrokeColor);
        _stroke.StrokeThickness = StrokeThickness;
        _stroke.Fill = null;
        _stroke.HorizontalAlignment = HorizontalAlignment.Left;
        _stroke.VerticalAlignment = VerticalAlignment.Top;
        _stroke.IsHitTestVisible = false;
        _host.Children.Add(_stroke);

        Loaded += (_, _) =>
        {
            ApplyShadow();
            ApplyClip();
        };
        SizeChanged += (_, _) => ApplyClip();
        _host.SizeChanged += (_, _) => ApplyClip();
    }

    /// <summary>Frozen Blur：材质定格后额外压暗一档，和 Liquid Glass 区分开。</summary>
    public void SetTintBoost(double boost)
    {
        _tint.Background = new SolidColorBrush(Color.FromArgb(
            (byte)Math.Clamp(99 + boost * 255, 0, 255), 8, 8, 8));
    }

    public void SetPinch(double pinch)
    {
        if (Math.Abs(Pinch - pinch) < 0.0005)
        {
            return;
        }
        Pinch = pinch;
        ApplyClip();
    }

    /// <summary>
    /// 把窗口级截屏贴到本表面上：offset 为该表面左上角在窗口内的位置（DIP），
    /// scale 为整体缩放（设置页 Size 滑杆）。图片与裁剪都在同一套局部坐标里算。
    /// </summary>
    public void SetSnapshot(WriteableBitmap? bitmap, double windowWidth, double windowHeight,
        double offsetX, double offsetY, double scale)
    {
        if (!ReferenceEquals(_image.Source, bitmap))
        {
            _image.Source = bitmap;
        }
        if (bitmap is null)
        {
            return;
        }
        var s = scale <= 0 ? 1 : scale;
        var width = windowWidth / s;
        var height = windowHeight / s;
        if (Math.Abs(_image.Width - width) > 0.01)
        {
            _image.Width = width;
        }
        if (Math.Abs(_image.Height - height) > 0.01)
        {
            _image.Height = height;
        }
        _imageTransform.X = -offsetX / s;
        _imageTransform.Y = -offsetY / s;
    }

    private void ApplyClip()
    {
        if (ActualWidth <= 0 || ActualHeight <= 0)
        {
            return;
        }
        if (Math.Abs(_lastWidth - ActualWidth) < 0.01
            && Math.Abs(_lastHeight - ActualHeight) < 0.01
            && Math.Abs(_lastPinch - Pinch) < 0.0005
            && _lastClipKey == ClipKey)
        {
            return;
        }
        _lastWidth = ActualWidth;
        _lastHeight = ActualHeight;
        _lastPinch = Pinch;
        _lastClipKey = ClipKey;

        var radius = CornerRadiusOverride >= 0
            ? Math.Min(CornerRadiusOverride, Math.Min(ActualWidth, ActualHeight) / 2)
            : Math.Min(ActualHeight / 2, ActualWidth / 2);

        try
        {
            var visual = ElementCompositionPreview.GetElementVisual(_host);
            var compositor = visual.Compositor;
            CompositionGeometry geometry;
            if (CustomClip is not null)
            {
                geometry = CustomClip(ActualWidth, ActualHeight, compositor);
            }
            else if (UseBone && Pinch > 0.0001)
            {
                using var canvas = RubberPath.ToCanvasGeometry(ActualWidth, ActualHeight, Pinch);
                geometry = compositor.CreatePathGeometry(new CompositionPath(canvas));
            }
            else
            {
                var rounded = compositor.CreateRoundedRectangleGeometry();
                rounded.Size = new Vector2((float)ActualWidth, (float)ActualHeight);
                rounded.CornerRadius = new Vector2((float)radius, (float)radius);
                geometry = rounded;
            }
            _clip = compositor.CreateGeometricClip(geometry);
            visual.Clip = _clip;
        }
        catch
        {
        }

        if (ShowStroke && CustomClip is null)
        {
            _stroke.Stroke = new SolidColorBrush(StrokeColor);
            _stroke.StrokeThickness = StrokeThickness;
            if (UseBone && Pinch > 0.0001)
            {
                _stroke.Data = RubberPath.ToPathGeometry(ActualWidth, ActualHeight, Pinch, 0.5);
            }
            else
            {
                _stroke.Data = RoundedRectPath(ActualWidth, ActualHeight, 0.5, 0.5,
                    radius - 0.5);
            }
        }
        else
        {
            _stroke.Data = null;
        }
    }

    private static PathGeometry RoundedRectPath(double width, double height, double x, double y, double radius)
    {
        var r = Math.Max(0.5, radius);
        var w = Math.Max(0.5, width - x * 2);
        var h = Math.Max(0.5, height - y * 2);
        r = Math.Min(r, Math.Min(w, h) / 2);
        var geometry = new PathGeometry();
        var figure = new PathFigure { StartPoint = new Point(x + r, y), IsClosed = true };
        void Arc(double px, double py) => figure.Segments.Add(new ArcSegment
        {
            Point = new Point(px, py),
            Size = new Size(r, r),
            SweepDirection = SweepDirection.Clockwise,
        });
        void Line(double px, double py) => figure.Segments.Add(new LineSegment { Point = new Point(px, py) });

        Line(x + w - r, y);
        Arc(x + w, y + r);
        Line(x + w, y + h - r);
        Arc(x + w - r, y + h);
        Line(x + r, y + h);
        Arc(x, y + h - r);
        Line(x, y + r);
        Arc(x + r, y);
        geometry.Figures.Add(figure);
        return geometry;
    }

    public void ApplyShadow(double opacity = 0.55, double blur = 18)
    {
        if (_shadowApplied)
        {
            return;
        }
        _shadowApplied = true;
        try
        {
            // 该 SDK 的 Composition Visual 不再暴露 Shadow，改用 XAML ThemeShadow。
            // Translation 的 X/Y 会真的平移元素渲染（只有 Z 是阴影深度），
            // 这里若填 Y 偏移会把玻璃整体往下挪、衬得内容偏上，故 X/Y 必须为 0。
            _host.Shadow = new ThemeShadow();
            _host.Translation = new Vector3(0, 0, (float)blur);
        }
        catch
        {
        }
    }

    public void ClearShadow()
    {
        try
        {
            _host.Shadow = null;
        }
        catch
        {
        }
    }
}
