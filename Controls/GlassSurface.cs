using System;
using System.Numerics;
using AnchorWindows.DesignSystem;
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

// 背景取景与阴影独立承载，只有玻璃内容应用几何裁剪。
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
    private readonly VisualShadow _shadow;

    public double Pinch { get; private set; }
    public bool UseBone { get; set; } = true;
    public bool ShowStroke { get; set; } = true;
    public Color StrokeColor { get; set; } = DMDesign.PillStroke;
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
        _shadow = VisualShadow.Attach(this, DMDesign.GlassShadow.A / 255.0,
            DMDesign.GlassShadowRadius, DMDesign.GlassShadowY);

        _image.Stretch = Stretch.Fill;
        _image.HorizontalAlignment = HorizontalAlignment.Left;
        _image.VerticalAlignment = VerticalAlignment.Top;
        _image.IsHitTestVisible = false;
        _image.RenderTransform = _imageTransform;
        // 截屏大于控件，Canvas 避免图片在平移取景前先被 Grid 布局裁掉。
        var snapshotLayer = new Canvas { IsHitTestVisible = false };
        snapshotLayer.Children.Add(_image);
        _host.Children.Add(snapshotLayer);

        SetTintBoost(0);
        _host.Children.Add(_tint);

        _overlay.Background = new SolidColorBrush(Color.FromArgb(
            (byte)Math.Round(DMDesign.GlassOverlayAlpha * 255), 255, 255, 255));
        _host.Children.Add(_overlay);

        _stroke.Stroke = new SolidColorBrush(StrokeColor);
        _stroke.StrokeThickness = StrokeThickness;
        _stroke.Fill = null;
        _stroke.HorizontalAlignment = HorizontalAlignment.Left;
        _stroke.VerticalAlignment = VerticalAlignment.Top;
        _stroke.IsHitTestVisible = false;
        _host.Children.Add(_stroke);

        Loaded += (_, _) => ApplyClip();
        SizeChanged += (_, _) => ApplyClip();
        _host.SizeChanged += (_, _) => ApplyClip();
    }

    /// <summary>Frozen Blur：材质定格后额外压暗一档，和 Liquid Glass 区分开。</summary>
    public void SetTintBoost(double boost)
    {
        _tint.Background = new SolidColorBrush(Color.FromArgb(
            (byte)Math.Round(Math.Clamp(DMDesign.GlassTintAlpha + boost, 0, 1) * 255), 8, 8, 8));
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
        if (_image.Width != width)
        {
            _image.Width = width;
        }
        if (_image.Height != height)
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
            _shadow.Update(ActualWidth, ActualHeight, geometry);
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

    public void ApplyShadow(double opacity = 0.55, double blur = DMDesign.GlassShadowRadius,
        double offsetY = DMDesign.GlassShadowY)
        => _shadow.Configure(opacity, blur, offsetY);
}
