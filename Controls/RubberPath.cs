using System;
using System.Numerics;
using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace AnchorWindows.Controls;

/// <summary>
/// 对标 Mac RubberShape：两端全高、中间随 pinch 收窄的「骨头」路径。
/// 贝塞尔中点位移 = 0.75 * dip，故 dip = 1.333 * pinch * r。
/// </summary>
public static class RubberPath
{
    private const double K = 0.5523;

    public static PathGeometry ToPathGeometry(double width, double height, double pinch, double inset = 0)
    {
        var (w, h) = (width - inset * 2, height - inset * 2);
        var r = h / 2;
        var geometry = new PathGeometry();
        if (w <= 2 * r || h <= 0)
        {
            // 退化宽度：用一条普通胶囊路径兜底，避免宽度动画早期出现断裂
            var pill = new PathFigure
            {
                StartPoint = new Point(inset + r, inset),
                IsClosed = true,
                IsFilled = true,
            };
            pill.Segments.Add(new ArcSegment
            {
                Point = new Point(inset + w - r, inset),
                Size = new Size(r, r),
                SweepDirection = SweepDirection.Clockwise,
                IsLargeArc = false,
            });
            pill.Segments.Add(new ArcSegment
            {
                Point = new Point(inset + w - r, inset + h),
                Size = new Size(r, r),
                SweepDirection = SweepDirection.Clockwise,
                IsLargeArc = false,
            });
            pill.Segments.Add(new ArcSegment
            {
                Point = new Point(inset + r, inset + h),
                Size = new Size(r, r),
                SweepDirection = SweepDirection.Clockwise,
                IsLargeArc = false,
            });
            pill.Segments.Add(new ArcSegment
            {
                Point = new Point(inset + r, inset),
                Size = new Size(r, r),
                SweepDirection = SweepDirection.Clockwise,
                IsLargeArc = false,
            });
            geometry.Figures.Add(pill);
            return geometry;
        }

        var span = w - 2 * r;
        var dip = 1.333 * Math.Clamp(pinch, 0, 1) * r;
        var c = span * 0.28;
        double x0 = inset, y0 = inset;

        var fig = new PathFigure
        {
            StartPoint = new Point(x0 + r, y0),
            IsClosed = true,
            IsFilled = true,
        };

        void Bez(double c1x, double c1y, double c2x, double c2y, double px, double py) =>
            fig.Segments.Add(new BezierSegment
            {
                Point1 = new Point(x0 + c1x, y0 + c1y),
                Point2 = new Point(x0 + c2x, y0 + c2y),
                Point3 = new Point(x0 + px, y0 + py),
            });

        // 上边界
        Bez(r + c, dip, w - r - c, dip, w - r, 0);
        // 右端半圆
        Bez(w - r + r * K, 0, w, r - r * K, w, r);
        Bez(w, r + r * K, w - r + r * K, h, w - r, h);
        // 下边界
        Bez(w - r - c, h - dip, r + c, h - dip, r, h);
        // 左端半圆
        Bez(r - r * K, h, 0, r + r * K, 0, r);
        Bez(0, r - r * K, r - r * K, 0, r, 0);

        geometry.Figures.Add(fig);
        return geometry;
    }

    /// <summary>同一条路径的 Win2D 版本，用于 Composition 的 GeometricClip。</summary>
    public static CanvasGeometry ToCanvasGeometry(double width, double height, double pinch)
    {
        var w = width;
        var h = height;
        var r = h / 2;
        using var builder = new CanvasPathBuilder(CanvasDevice.GetSharedDevice());
        if (w <= 2 * r || h <= 0)
        {
            builder.BeginFigure((float)Math.Max(r, 0), 0);
            builder.AddLine((float)w, (float)r);
            builder.AddLine((float)Math.Max(r, 0), (float)h);
            builder.AddLine(0, (float)r);
            builder.EndFigure(CanvasFigureLoop.Closed);
            return CanvasGeometry.CreatePath(builder);
        }

        var span = w - 2 * r;
        var dip = 1.333 * Math.Clamp(pinch, 0, 1) * r;
        var c = span * 0.28;

        builder.BeginFigure((float)r, 0);
        builder.AddCubicBezier(new Vector2((float)(r + c), (float)dip),
            new Vector2((float)(w - r - c), (float)dip), new Vector2((float)(w - r), 0));
        builder.AddCubicBezier(new Vector2((float)(w - r + r * K), 0),
            new Vector2((float)w, (float)(r - r * K)), new Vector2((float)w, (float)r));
        builder.AddCubicBezier(new Vector2((float)w, (float)(r + r * K)),
            new Vector2((float)(w - r + r * K), (float)h), new Vector2((float)(w - r), (float)h));
        builder.AddCubicBezier(new Vector2((float)(w - r - c), (float)(h - dip)),
            new Vector2((float)(r + c), (float)(h - dip)), new Vector2((float)r, (float)h));
        builder.AddCubicBezier(new Vector2((float)(r - r * K), (float)h),
            new Vector2(0, (float)(r + r * K)), new Vector2(0, (float)r));
        builder.AddCubicBezier(new Vector2(0, (float)(r - r * K)),
            new Vector2((float)(r - r * K), 0), new Vector2((float)r, 0));
        builder.EndFigure(CanvasFigureLoop.Closed);
        return CanvasGeometry.CreatePath(builder);
    }

    /// <summary>悬停气泡：圆角矩形 + 三角尾，尾巴按被指向元素中心摆放。</summary>
    public static CanvasGeometry TooltipGeometry(double width, double height, bool arrowUp,
        double radius, double tailWidth, double tailHeight, double tailX)
    {
        var device = CanvasDevice.GetSharedDevice();
        var body = arrowUp
            ? new Rect(0, tailHeight, width, height - tailHeight)
            : new Rect(0, 0, width, height - tailHeight);
        using var bodyGeometry = CanvasGeometry.CreateRoundedRectangle(device, (float)body.X,
            (float)body.Y, (float)body.Width, (float)body.Height, (float)radius, (float)radius);
        var clamped = Math.Clamp(tailX, body.X + radius + tailWidth / 2,
            body.X + body.Width - radius - tailWidth / 2);
        var half = tailWidth / 2;
        var tipY = arrowUp ? 0 : height;
        var baseY = arrowUp ? body.Y + 0.5 : body.Y + body.Height - 0.5;
        var points = new[]
        {
            new Vector2((float)(clamped - half), (float)baseY),
            new Vector2((float)clamped, (float)tipY),
            new Vector2((float)(clamped + half), (float)baseY),
        };
        using var tail = CanvasGeometry.CreatePolygon(device, points);
        return bodyGeometry.CombineWith(tail, Matrix3x2.Identity, CanvasGeometryCombine.Union);
    }
}
