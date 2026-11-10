using System;
using System.Numerics;
using AnchorWindows.DesignSystem;
using AnchorWindows.Model;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;

namespace AnchorWindows.Controls;

/// <summary>
/// 提交后的白色进度圆环：深色内圆 + 剩余比例白描边（顶部留缺口）+ 剩余分钟数。
/// hover 右上角浮出 ×；点圆环暂停 / 继续。
/// </summary>
public sealed class CountdownRing : Grid
{
    private readonly Path _progress = new();
    private readonly Ellipse _track = new();
    private readonly TextBlock _minutes;
    private readonly Grid _pauseIcon = new();
    private readonly Border _deleteBadge;
    private TimerReminder? _timer;
    private DateTime _now;
    private bool _hovered;

    public event Action? HoverChanged;

    public CountdownRing()
    {
        Width = DMDesign.CountdownRingSize;
        Height = DMDesign.CountdownRingSize;
        Background = new SolidColorBrush(Colors.Transparent);

        _track.Fill = new SolidColorBrush(Color.FromArgb(255, 33, 33, 33));
        _track.Stroke = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255));
        _track.StrokeThickness = DMDesign.CountdownRingLineWidth;
        Children.Add(_track);

        _progress.StrokeThickness = DMDesign.CountdownRingLineWidth;
        _progress.StrokeStartLineCap = PenLineCap.Round;
        _progress.StrokeEndLineCap = PenLineCap.Round;
        _progress.Stroke = new SolidColorBrush(Colors.White);
        Children.Add(_progress);

        _minutes = new TextBlock
        {
            FontSize = 12,
            FontWeight = FontWeights.Medium,
            Foreground = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Children.Add(_minutes);

        _pauseIcon.Visibility = Visibility.Collapsed;
        var bars = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        for (var i = 0; i < 2; i++)
        {
            bars.Children.Add(new Border
            {
                Width = 2,
                Height = 8,
                CornerRadius = new CornerRadius(1),
                Background = new SolidColorBrush(Color.FromArgb(191, 255, 255, 255)),
            });
        }
        _pauseIcon.Children.Add(bars);
        Children.Add(_pauseIcon);

        _deleteBadge = new Border
        {
            Width = 13,
            Height = 13,
            CornerRadius = new CornerRadius(6.5),
            Background = new SolidColorBrush(Color.FromArgb(255, 89, 89, 89)),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed,
            RenderTransform = new CompositeTransform { TranslateX = 4, TranslateY = -4 },
        };
        var x = new Path
        {
            Stroke = new SolidColorBrush(Colors.White),
            StrokeThickness = 1.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Data = XGeometry(3.5, 3.5, 9.5, 9.5),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        var x2 = new Path
        {
            Stroke = new SolidColorBrush(Colors.White),
            StrokeThickness = 1.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Data = XGeometry(9.5, 3.5, 3.5, 9.5),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        _deleteBadge.Child = new Grid();
        ((Grid)_deleteBadge.Child).Children.Add(x);
        ((Grid)_deleteBadge.Child).Children.Add(x2);
        Children.Add(_deleteBadge);

        // 点击（暂停 / 删除）由 WidgetWindow 统一在 PointerReleased 判定，
        // 这样拖窗口时不会顺带触发圆环动作。
        PointerEntered += (_, _) =>
        {
            _hovered = true;
            _deleteBadge.Visibility = Visibility.Visible;
            HoverChanged?.Invoke();
        };
        PointerExited += (_, _) =>
        {
            _hovered = false;
            _deleteBadge.Visibility = Visibility.Collapsed;
            HoverChanged?.Invoke();
        };
        Loaded += (_, _) => AttachShadow();
    }

    private void AttachShadow()
    {
        if (ShadowAttached)
        {
            return;
        }
        ShadowAttached = true;
        VisualShadow.AttachFixed(this, Width, Height, 0.35, 6, 2, compositor =>
        {
            var ellipse = compositor.CreateEllipseGeometry();
            ellipse.Center = new Vector2((float)(Width / 2), (float)(Height / 2));
            ellipse.Radius = new Vector2((float)(Width / 2), (float)(Height / 2));
            return ellipse;
        });
    }

    private bool ShadowAttached { get; set; }

    private static PathGeometry XGeometry(double x1, double y1, double x2, double y2)
    {
        var geometry = new PathGeometry();
        var figure = new PathFigure { StartPoint = new Point(x1, y1) };
        figure.Segments.Add(new LineSegment { Point = new Point(x2, y2) });
        geometry.Figures.Add(figure);
        return geometry;
    }

    public Guid TimerId => _timer?.Id ?? Guid.Empty;

    public bool IsDeleteBadgeSource(DependencyObject? source) => InPath(source, _deleteBadge);

    public bool ContainsSource(DependencyObject? source) => InPath(source, this);

    private static bool InPath(DependencyObject? source, DependencyObject ancestor)
    {
        while (source is not null)
        {
            if (ReferenceEquals(source, ancestor))
            {
                return true;
            }
            source = VisualTreeHelper.GetParent(source);
        }
        return false;
    }

    public void Update(TimerReminder timer, DateTime now)
    {
        _timer = timer;
        _now = now;
        var remaining = Math.Max(0, timer.Remaining(now));
        var fraction = timer.Duration > 0
            ? Math.Clamp(remaining / timer.Duration, 0.02, 1.0)
            : 0;
        var minutes = (int)Math.Ceiling(remaining / 60);

        _minutes.Text = minutes.ToString();
        var paused = timer.State == TimerState.Paused;
        _minutes.Visibility = paused ? Visibility.Collapsed : Visibility.Visible;
        _pauseIcon.Visibility = paused ? Visibility.Visible : Visibility.Collapsed;
        _progress.Stroke = new SolidColorBrush(paused
            ? Color.FromArgb(115, 255, 255, 255)
            : Colors.White);
        _progress.Data = ArcGeometry(DMDesign.CountdownRingSize / 2, DMDesign.CountdownRingSize / 2,
            (DMDesign.CountdownRingSize - DMDesign.CountdownRingLineWidth) / 2, fraction);
    }

    /// <summary>从 12 点方向顺时针画剩余比例；1.0 时拆成两段圆弧画整圈。</summary>
    private static PathGeometry ArcGeometry(double cx, double cy, double radius, double fraction)
    {
        var geometry = new PathGeometry();
        if (fraction >= 0.999)
        {
            var top = new Point(cx, cy - radius);
            var bottom = new Point(cx, cy + radius);
            var half1 = new PathFigure { StartPoint = top };
            half1.Segments.Add(new ArcSegment
            {
                Point = bottom,
                Size = new Size(radius, radius),
                SweepDirection = SweepDirection.Clockwise,
                IsLargeArc = false,
            });
            half1.Segments.Add(new ArcSegment
            {
                Point = top,
                Size = new Size(radius, radius),
                SweepDirection = SweepDirection.Clockwise,
                IsLargeArc = false,
            });
            geometry.Figures.Add(half1);
            return geometry;
        }

        var angle = fraction * Math.PI * 2;
        var start = new Point(cx, cy - radius);
        var end = new Point(
            cx + radius * Math.Sin(angle),
            cy - radius * Math.Cos(angle));
        var figure = new PathFigure { StartPoint = start };
        figure.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(radius, radius),
            SweepDirection = SweepDirection.Clockwise,
            IsLargeArc = fraction > 0.5,
        });
        geometry.Figures.Add(figure);
        return geometry;
    }

    public double CenterX(FrameworkElement root)
    {
        try
        {
            return TransformToVisual(root).TransformPoint(new Point(ActualWidth / 2, 0)).X;
        }
        catch
        {
            return DMDesign.ContainerWidth / 2;
        }
    }

    public bool Hovered => _hovered;
}
