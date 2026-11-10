using System;
using System.Numerics;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;

namespace AnchorWindows.Controls;

internal sealed class VisualShadow
{
    private readonly Compositor _compositor;
    private readonly SpriteVisual _caster;
    private readonly ShapeVisual _maskVisual;
    private readonly CompositionSpriteShape _maskShape;
    private readonly CompositionVisualSurface _maskSurface;
    private readonly DropShadow _shadow;

    private VisualShadow(Panel parent, double opacity, double blur, double offsetY)
    {
        _compositor = ElementCompositionPreview.GetElementVisual(parent).Compositor;
        // 阴影只在合成层向外延展，不能让超大 XAML 元素触发布局裁剪。
        var layer = new Canvas { IsHitTestVisible = false };
        parent.Children.Insert(0, layer);

        _maskShape = _compositor.CreateSpriteShape();
        _maskShape.FillBrush = _compositor.CreateColorBrush(Colors.White);
        _maskVisual = _compositor.CreateShapeVisual();
        _maskVisual.Shapes.Add(_maskShape);
        _maskSurface = _compositor.CreateVisualSurface();
        _maskSurface.SourceVisual = _maskVisual;

        _shadow = _compositor.CreateDropShadow();
        _shadow.Color = Colors.Black;
        _shadow.Mask = _compositor.CreateSurfaceBrush(_maskSurface);
        Configure(opacity, blur, offsetY);

        _caster = _compositor.CreateSpriteVisual();
        _caster.Shadow = _shadow;
        ElementCompositionPreview.SetElementChildVisual(layer, _caster);
    }

    public static VisualShadow Attach(Panel parent, double opacity, double blur, double offsetY)
        => new(parent, opacity, blur, offsetY);

    public static void AttachFixed(Panel parent, double width, double height,
        double opacity, double blur, double offsetY,
        Func<Compositor, CompositionGeometry> geometryFactory)
    {
        var shadow = new VisualShadow(parent, opacity, blur, offsetY);
        shadow.Update(width, height, geometryFactory(shadow._compositor));
    }

    public void Configure(double opacity, double blur, double offsetY)
    {
        _shadow.Opacity = (float)opacity;
        _shadow.BlurRadius = (float)blur;
        _shadow.Offset = new Vector3(0, (float)offsetY, 0);
    }

    public void Update(double width, double height, CompositionGeometry geometry)
    {
        var size = new Vector2((float)width, (float)height);
        _caster.Size = size;
        _maskVisual.Size = size;
        _maskSurface.SourceSize = size;
        _maskShape.Geometry = geometry;
    }
}
