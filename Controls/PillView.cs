using System;
using System.Collections.Generic;
using System.Globalization;
using AnchorWindows.DesignSystem;
using AnchorWindows.Model;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.UI;
using Windows.UI.Text;

namespace AnchorWindows.Controls;

/// <summary>
/// 胶囊：玻璃外壳 + 「时间块 / 标题 / 提交或拉伸手柄」。
/// 常驻完整文本模式时，玻璃只有一份，只读层与草稿层按 draftProgress 交叉淡化。
/// </summary>
public sealed class PillView : Grid
{
    private static readonly Color White = Colors.White;

    private readonly GlassSurface _glass = new();
    private readonly Grid _contentHost = new();
    private readonly ScaleTransform _contentScale = new();
    private readonly Grid _draftLayer = new();
    private readonly Grid _readonlyLayer = new();
    private readonly Border _timeBlock;
    private readonly Grid _modeHost = new() { Width = DMDesign.ClockSize, Height = DMDesign.ClockSize };
    private readonly Grid _clockIcon = new();
    private readonly Grid _checkIcon = new();
    private readonly CompositeTransform _clockTransform = new() { CenterX = DMDesign.ClockSize / 2, CenterY = DMDesign.ClockSize / 2 };
    private readonly CompositeTransform _checkTransform = new() { CenterX = DMDesign.ClockSize / 2, CenterY = DMDesign.ClockSize / 2 };
    private readonly TextBlock _minuteText;
    private readonly TextBox _minuteBox;
    private readonly Rectangle _sweep;
    private readonly ValueTuple<RotateTransform, TranslateTransform> _sweepTransforms;
    private readonly TextBox _titleBox;
    private readonly TextBlock _subtitle;
    private readonly TextBlock _fullTextTitle;
    private readonly Grid _submitButton;
    private readonly Grid _handle;
    private readonly Grid _preview;
    private readonly GlassSurface _previewGlass = new();
    private readonly TextBlock _previewText;
    private readonly TextBlock _readonlyTitle;
    private readonly TextBlock _readonlyMinutes;

    private TimerReminder? _timer;
    private TimerReminder? _readonlyTimer;
    private bool _hasPersistent;
    private double _draftProgress = 1;
    private bool _editing;
    private bool _editingTime;
    private int? _stretchMinutes;
    private double _stretchDx;
    private int _lastMinute;
    private double _dragStartX;
    private Point _pressPoint;
    private double _pressCursorX;
    private int _dragBase;
    private bool _pressed;
    private bool _dragging;
    private double _appearedAt;
    private double _modeProgress;
    private double _contentAlpha = 1;
    private double _contentScaleValue = 1;
    private readonly Tween _modeTween = new();
    private readonly Tween _sweepTween = new();

    public event Action? EditRequested;
    public event Action<bool>? EditingChanged;
    public event Action? StretchTick;
    public event Action<double, int>? StretchMoved;
    public event Action<int>? StretchEnded;

    public GlassSurface Glass => _glass;
    public GlassSurface PreviewGlass => _previewGlass;
    public bool IsEditing => _editing;
    public bool IsTimeEditing => _editingTime;
    public bool PreviewVisible => _editingTime;
    public double Pinch { get; private set; }

    public PillView()
    {
        Height = DMDesign.PillHeight;
        Background = new SolidColorBrush(Colors.Transparent);
        Children.Add(_glass);

        // 只读层与草稿层共用同一份玻璃，整体做 opacity / scale 出现动画
        _contentHost.Background = new SolidColorBrush(Colors.Transparent);
        _contentHost.RenderTransformOrigin = new Point(0.5, 0.5);
        _contentHost.RenderTransform = _contentScale;
        Children.Add(_contentHost);

        // ---- 只读层（Display full text in the widget）----
        _readonlyLayer.Margin = new Thickness(13, 0, 13, 0);
        _readonlyLayer.IsHitTestVisible = false;
        _readonlyLayer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _readonlyLayer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _readonlyTitle = MakeText(string.Empty, 12.5, FontWeights.SemiBold, White);
        _readonlyTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        _readonlyTitle.TextWrapping = TextWrapping.NoWrap;
        _readonlyTitle.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_readonlyTitle, 0);
        _readonlyLayer.Children.Add(_readonlyTitle);

        var minutesPill = new Border
        {
            Height = 24,
            Padding = new Thickness(10, 0, 10, 0),
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Child = _readonlyMinutes = MakeText(string.Empty, 11.5, FontWeights.Normal,
                Color.FromArgb(173, 255, 255, 255)),
        };
        Grid.SetColumn(minutesPill, 1);
        _readonlyLayer.Children.Add(minutesPill);
        _contentHost.Children.Add(_readonlyLayer);

        // ---- 草稿层 ----
        _draftLayer.Margin = new Thickness(6, 0, 6, 0);
        _draftLayer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // 140 非编辑态：时间块 + 手柄已占满，标题列必须能让位，否则手柄会被挤出胶囊右缘、
        // 落在父级命中区之外（点不到也拖不动）。编辑态宽度 198 时输入框自己再撑到 48。
        _draftLayer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 0 });
        _draftLayer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _contentHost.Children.Add(_draftLayer);

        // 时间块
        _modeHost.Background = new SolidColorBrush(Colors.Transparent);
        _modeHost.Children.Add(_clockIcon);
        _modeHost.Children.Add(_checkIcon);
        BuildModeIcons();
        _clockIcon.RenderTransform = _clockTransform;
        _checkIcon.RenderTransform = _checkTransform;

        _minuteText = MakeText(string.Empty, DMDesign.MinuteTextSize, FontWeights.Normal, White);
        _minuteText.VerticalAlignment = VerticalAlignment.Center;

        _minuteBox = new TextBox
        {
            Width = DMDesign.TimeFieldWidth,
            // 单行 TextBox 模板把文字顶对齐、行盒留白随字体变化；交给内容撑高（MinHeight=0）
            // 再由 VerticalAlignment 居中。bundled MiSans 下实测仍偏上约 6pt，
            // 用 top margin 12.5 补偿（居中时等效下移一半），与显示态 TextBlock 基线对齐。
            MinHeight = 0,
            Margin = new Thickness(0, 12.5, 0, 0),
            FontSize = DMDesign.MinuteTextSize,
            Foreground = new SolidColorBrush(White),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap,
            AcceptsReturn = false,
            Visibility = Visibility.Collapsed,
            Background = new SolidColorBrush(Colors.Transparent),
        };
        MakeTextBoxTransparent(_minuteBox);
        _minuteBox.PointerPressed += (_, _) => WidgetInteraction.SuppressDrag = true;
        _minuteBox.TextChanged += (_, _) =>
        {
            var digits = new string(Array.FindAll(_minuteBox.Text.ToCharArray(), char.IsDigit));
            if (digits.Length > 3)
            {
                digits = digits[..3];
            }
            if (digits != _minuteBox.Text)
            {
                _minuteBox.Text = digits;
                _minuteBox.SelectionStart = digits.Length;
            }
            UpdatePreview();
        };
        _minuteBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter || e.Key == Windows.System.VirtualKey.Escape)
            {
                CommitTimeEdit();
                e.Handled = true;
            }
        };
        _minuteBox.LostFocus += (_, _) => CommitTimeEdit();

        var minuteHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
        minuteHost.Children.Add(_minuteText);
        minuteHost.Children.Add(_minuteBox);
        minuteHost.Background = new SolidColorBrush(Colors.Transparent);
        minuteHost.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            WidgetInteraction.SuppressDrag = true;
            if (!_editing)
            {
                RequestEdit();
                return;
            }
            BeginTimeEdit();
        };

        var timeStack = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 7,
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(8, 0, 8, 0),
        };
        timeStack.Children.Add(_modeHost);
        timeStack.Children.Add(minuteHost);

        _modeHost.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            WidgetInteraction.SuppressDrag = true;
            if (!_editing)
            {
                RequestEdit();
                return;
            }
            ToggleMode();
        };

        // 切模式光扫
        var band = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
        };
        band.GradientStops.Add(new GradientStop { Color = Colors.Transparent, Offset = 0 });
        band.GradientStops.Add(new GradientStop { Color = Color.FromArgb(33, 255, 255, 255), Offset = 0.25 });
        band.GradientStops.Add(new GradientStop { Color = Color.FromArgb(71, 255, 255, 255), Offset = 0.5 });
        band.GradientStops.Add(new GradientStop { Color = Color.FromArgb(33, 255, 255, 255), Offset = 0.75 });
        band.GradientStops.Add(new GradientStop { Color = Colors.Transparent, Offset = 1 });
        _sweep = new Rectangle
        {
            Width = 60,
            Height = 66,
            Fill = band,
            IsHitTestVisible = false,
            Opacity = 0,
        };
        var rotate = new RotateTransform { Angle = 16, CenterX = 30, CenterY = 33 };
        var translate = new TranslateTransform { X = -80 };
        var group = new TransformGroup();
        group.Children.Add(rotate);
        group.Children.Add(translate);
        _sweep.RenderTransform = group;
        _sweepTransforms = (rotate, translate);
        var sweepHost = new Grid { IsHitTestVisible = false };
        sweepHost.Children.Add(_sweep);

        var timeGrid = new Grid();
        timeGrid.Children.Add(timeStack);
        timeGrid.Children.Add(sweepHost);

        _timeBlock = new Border
        {
            Height = DMDesign.TimeBlockHeight,
            CornerRadius = new CornerRadius(DMDesign.TimeBlockCornerRadius),
            Background = new SolidColorBrush(Colors.Transparent),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = timeGrid,
        };
        Grid.SetColumn(_timeBlock, 0);
        _draftLayer.Children.Add(_timeBlock);

        // 标题输入
        _titleBox = new TextBox
        {
            MinWidth = 48,
            MinHeight = 0,
            FontSize = 12,
            Foreground = new SolidColorBrush(White),
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            // WinUI 单行 TextBox 模板文字顶对齐、行盒留白随字体变化；bundled MiSans 下
            // 实测偏上约 6pt，top margin 12.5 等效下移一半，和左侧时间块文字基线对齐。
            Margin = new Thickness(9, 12.5, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.NoWrap,
            AcceptsReturn = false,
            Visibility = Visibility.Collapsed,
            Background = new SolidColorBrush(Colors.Transparent),
        };
        MakeTextBoxTransparent(_titleBox);
        _titleBox.PointerPressed += (_, _) => WidgetInteraction.SuppressDrag = true;
        _titleBox.KeyDown += (_, e) =>
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                Submit();
                e.Handled = true;
            }
        };
        Grid.SetColumn(_titleBox, 1);
        _draftLayer.Children.Add(_titleBox);

        _subtitle = MakeText(string.Empty, 11, FontWeights.Normal, Color.FromArgb(107, 255, 255, 255));
        _subtitle.Margin = new Thickness(9, 0, 0, 0);
        _subtitle.VerticalAlignment = VerticalAlignment.Center;
        _subtitle.TextWrapping = TextWrapping.NoWrap;
        Grid.SetColumn(_subtitle, 1);
        _draftLayer.Children.Add(_subtitle);

        _fullTextTitle = MakeText(string.Empty, 11.5, FontWeights.Medium,
            Color.FromArgb(235, 255, 255, 255));
        _fullTextTitle.Margin = new Thickness(9, 0, 0, 0);
        _fullTextTitle.VerticalAlignment = VerticalAlignment.Center;
        _fullTextTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        _fullTextTitle.TextWrapping = TextWrapping.NoWrap;
        _fullTextTitle.Visibility = Visibility.Collapsed;
        Grid.SetColumn(_fullTextTitle, 1);
        _draftLayer.Children.Add(_fullTextTitle);

        // 右侧：提交 / 拉伸手柄
        var rightHost = new Grid { VerticalAlignment = VerticalAlignment.Center };
        _submitButton = BuildSubmitButton();
        _submitButton.Visibility = Visibility.Collapsed;
        _handle = BuildHandle();
        rightHost.Children.Add(_submitButton);
        rightHost.Children.Add(_handle);
        Grid.SetColumn(rightHost, 2);
        _draftLayer.Children.Add(rightHost);

        // 手动输入时间时的到期时刻气泡（挂在胶囊上方，不被玻璃裁剪）
        _preview = new Grid
        {
            Width = DMDesign.TimePreviewWidth,
            Height = DMDesign.TimePreviewHeight,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        _previewGlass.HorizontalAlignment = HorizontalAlignment.Stretch;
        _previewGlass.VerticalAlignment = VerticalAlignment.Stretch;
        _previewGlass.ApplyShadow(0.28, 5, 2);
        _previewGlass.ShowStroke = false;
        _previewGlass.CornerRadiusOverride = DMDesign.TimePreviewRadius;
        _previewText = MakeText(string.Empty, 12, FontWeights.SemiBold, White);
        _previewText.HorizontalAlignment = HorizontalAlignment.Center;
        _previewText.VerticalAlignment = VerticalAlignment.Center;
        _preview.Children.Add(_previewGlass);
        _preview.Children.Add(_previewText);
        _preview.RenderTransform = new CompositeTransform
        {
            TranslateX = DMDesign.TimePreviewOffsetX,
            TranslateY = -(DMDesign.TimePreviewHeight + DMDesign.TimePreviewGap),
        };
        Children.Add(_preview);

        ApplyAppearance();
    }

    /// <summary>
    /// 点胶囊空白处进入编辑。手势判定在 WidgetWindow 里完成（要区分拖窗口与点击），
    /// 这里只保留 Mac 的三条门槛：只读态不接受、刚出现的 0.25s 内不响应、已编辑则忽略。
    /// </summary>
    public void TapForEdit()
    {
        if (_editing)
        {
            return;
        }
        if (_hasPersistent && _draftProgress <= 0.6)
        {
            return;
        }
        var now = Environment.TickCount64 / 1000.0;
        if (now - _appearedAt < 0.25)
        {
            return;
        }
        RequestEdit();
    }

    /// <summary>Mac 里 opacity/scale 只作用于胶囊内容；玻璃本体始终满不透明。</summary>
    public void SetContentAppearance(double opacity, double scale)
    {
        var o = Math.Clamp(opacity, 0, 1);
        var s = Math.Max(0.01, scale);
        if (Math.Abs(o - _contentAlpha) < 0.002 && Math.Abs(s - _contentScaleValue) < 0.002)
        {
            return;
        }
        _contentAlpha = o;
        _contentScaleValue = s;
        _contentHost.Opacity = o;
        _contentScale.ScaleX = s;
        _contentScale.ScaleY = s;
    }

    private static TextBlock MakeText(string text, double size, FontWeight weight, Color color) => new()
    {
        Text = text,
        FontSize = size,
        FontWeight = weight,
        Foreground = new SolidColorBrush(color),
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static void MakeTextBoxTransparent(TextBox box)
    {
        var transparent = new SolidColorBrush(Colors.Transparent);
        box.Resources["TextControlBackground"] = transparent;
        box.Resources["TextControlBackgroundFocused"] = transparent;
        box.Resources["TextControlBackgroundPointerOver"] = transparent;
        box.Resources["TextControlBorderBrush"] = transparent;
        box.Resources["TextControlBorderBrushFocused"] = transparent;
        box.Resources["TextControlBorderBrushPointerOver"] = transparent;
        box.Resources["TextControlForeground"] = new SolidColorBrush(Colors.White);
        box.Resources["TextControlForegroundFocused"] = new SolidColorBrush(Colors.White);
        box.Resources["TextControlForegroundPointerOver"] = new SolidColorBrush(Colors.White);

        // WinUI 单行 TextBox 自带清除「✕」，Mac 端没有；模板生效后按名字找出来压掉
        void HideClearButton()
        {
            if (FindDescendant(box, "DeleteButton") is { Visibility: Visibility.Visible } clear)
            {
                clear.Visibility = Visibility.Collapsed;
            }
        }
        box.Loaded += (_, _) => HideClearButton();
        box.LayoutUpdated += (_, _) => HideClearButton();
    }

    private static FrameworkElement? FindDescendant(DependencyObject root, string name)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement element && element.Name == name)
            {
                return element;
            }
            if (FindDescendant(child, name) is { } found)
            {
                return found;
            }
        }
        return null;
    }

    // MARK: 图标

    private void BuildModeIcons()
    {
        // 时钟：细描边圆 + 指向左上(10:30)的粗短圆头指针 + 中心点
        var clockCircle = new Ellipse
        {
            Width = DMDesign.ClockSize,
            Height = DMDesign.ClockSize,
            Stroke = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)),
            StrokeThickness = DMDesign.ClockLineWidth,
        };
        var hand = new Path
        {
            Stroke = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
            StrokeThickness = DMDesign.ClockHandWidth,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Data = LineGeometry(8.5, 8.5, 5.2, 5.2),
        };
        var dot = new Ellipse
        {
            Width = 2.5,
            Height = 2.5,
            Fill = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _clockIcon.Children.Add(clockCircle);
        _clockIcon.Children.Add(hand);
        _clockIcon.Children.Add(dot);
        _clockIcon.Opacity = 1;

        // 对勾：同一圈 + 折线
        var checkCircle = new Ellipse
        {
            Width = DMDesign.ClockSize,
            Height = DMDesign.ClockSize,
            Stroke = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)),
            StrokeThickness = DMDesign.ClockLineWidth,
        };
        var check = new Path
        {
            Stroke = new SolidColorBrush(Color.FromArgb(184, 255, 255, 255)),
            StrokeThickness = 1.4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            Data = PolylineGeometry((5.0, 8.6), (7.5, 11.1), (12.0, 5.7)),
        };
        _checkIcon.Children.Add(checkCircle);
        _checkIcon.Children.Add(check);
        _checkIcon.Opacity = 0;
        _checkTransform.ScaleX = 0.45;
        _checkTransform.ScaleY = 0.45;
        _checkTransform.Rotation = 75;
    }

    private static PathGeometry LineGeometry(double x1, double y1, double x2, double y2)
    {
        var geometry = new PathGeometry();
        var figure = new PathFigure { StartPoint = new Point(x1, y1) };
        figure.Segments.Add(new LineSegment { Point = new Point(x2, y2) });
        geometry.Figures.Add(figure);
        return geometry;
    }

    private static PathGeometry PolylineGeometry(params (double X, double Y)[] points)
    {
        var geometry = new PathGeometry();
        var figure = new PathFigure { StartPoint = new Point(points[0].X, points[0].Y) };
        var line = new PolyLineSegment();
        for (var i = 1; i < points.Length; i++)
        {
            line.Points.Add(new Point(points[i].X, points[i].Y));
        }
        figure.Segments.Add(line);
        geometry.Figures.Add(figure);
        return geometry;
    }

    // MARK: 提交 / 手柄

    private Grid BuildSubmitButton()
    {
        var grid = new Grid
        {
            Width = 20,
            Height = 20,
            Margin = new Thickness(0, 0, 2, 0),
            Background = new SolidColorBrush(Colors.Transparent),
        };
        grid.Children.Add(new Ellipse { Fill = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)) });
        var arrow = new Path
        {
            Stroke = new SolidColorBrush(Color.FromArgb(140, 255, 255, 255)),
            StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        var geometry = new PathGeometry();
        var shaft = new PathFigure { StartPoint = new Point(10, 15) };
        shaft.Segments.Add(new LineSegment { Point = new Point(10, 6.5) });
        geometry.Figures.Add(shaft);
        var head = new PathFigure { StartPoint = new Point(6.5, 10) };
        var poly = new PolyLineSegment();
        poly.Points.Add(new Point(10, 6.5));
        poly.Points.Add(new Point(13.5, 10));
        head.Segments.Add(poly);
        geometry.Figures.Add(head);
        arrow.Data = geometry;
        grid.Children.Add(arrow);
        grid.PointerPressed += (_, e) =>
        {
            e.Handled = true;
            WidgetInteraction.SuppressDrag = true;
            Submit();
        };
        return grid;
    }

    private Grid BuildHandle()
    {
        var grid = new Grid
        {
            Width = 18,
            Height = 24,
            Background = new SolidColorBrush(Colors.Transparent),
            Margin = new Thickness(0, 0, DMDesign.HandleTrailingInset, 0),
        };
        var bars = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = DMDesign.HandleBarSpacing,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        for (var i = 0; i < 3; i++)
        {
            bars.Children.Add(new Border
            {
                Width = DMDesign.HandleBarWidth,
                Height = DMDesign.HandleBarHeight,
                CornerRadius = new CornerRadius(DMDesign.HandleBarWidth / 2),
                Background = new SolidColorBrush(
                    Color.FromArgb((byte)(DMDesign.HandleBarOpacity * 255), 255, 255, 255)),
            });
        }
        grid.Children.Add(bars);

        grid.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grid).Properties.IsLeftButtonPressed)
            {
                return;
            }
            e.Handled = true;
            WidgetInteraction.SuppressDrag = true;
            // 对标 Mac 的 DragGesture(minimumDistance: 2)：只是点一下手柄不进入拉伸，
            // 也不触发松手后的编辑；移动超过 2 逻辑像素才开始拉伸。
            _pressed = true;
            _dragging = false;
            _pressPoint = e.GetCurrentPoint(grid).Position;
            _pressCursorX = CursorX();
            grid.CapturePointer(e.Pointer);
        };
        grid.PointerMoved += (_, e) =>
        {
            if (!_pressed)
            {
                return;
            }
            if (!_dragging)
            {
                var position = e.GetCurrentPoint(grid).Position;
                var moveX = position.X - _pressPoint.X;
                var moveY = position.Y - _pressPoint.Y;
                if (Math.Sqrt(moveX * moveX + moveY * moveY) < 2)
                {
                    return;
                }
                _dragging = true;
                _dragStartX = _pressCursorX;
                _dragBase = _timer is null ? 1 : Math.Max(1, (int)(_timer.Duration / 60));
                _lastMinute = _dragBase;
                _stretchDx = 0;
                _stretchMinutes = _dragBase;
                StretchMoved?.Invoke(0, _dragBase);
            }
            var dx = Math.Max(0, (CursorX() - _dragStartX) / Math.Max(0.01, XamlRoot?.RasterizationScale ?? 1));
            var minutes = Math.Clamp(
                _dragBase + (int)Math.Round(dx / DMDesign.StretchPointsPerMinute),
                DMDesign.StretchMinMinutes, DMDesign.StretchMaxMinutes);
            _stretchDx = dx;
            _stretchMinutes = minutes;
            StretchMoved?.Invoke(dx, minutes);
            if (minutes != _lastMinute)
            {
                _lastMinute = minutes;
                StretchTick?.Invoke();
            }
        };
        void End(PointerRoutedEventArgs e)
        {
            if (!_pressed)
            {
                return;
            }
            _pressed = false;
            grid.ReleasePointerCapture(e.Pointer);
            if (!_dragging)
            {
                return;
            }
            _dragging = false;
            var minutes = _stretchMinutes ?? _dragBase;
            _stretchMinutes = null;
            StretchEnded?.Invoke(minutes);
        }
        grid.PointerReleased += (_, e) => End(e);
        grid.PointerCaptureLost += (_, e) => End(e);
        return grid;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    private static double CursorX()
    {
        return GetCursorPos(out var point) ? point.X : 0;
    }

    private void Submit()
    {
        if (_timer is null)
        {
            return;
        }
        TimerManager.Shared.Submit(_timer.Id, _titleBox.Text, _timer.Mode);
        SetEditing(false);
    }

    // MARK: 状态

    public void Attach(TimerReminder? timer, TimerReminder? readonlyTimer, bool hasPersistent, double draftProgress)
    {
        var newTimer = timer;
        if (newTimer?.Id != _timer?.Id)
        {
            _appearedAt = Environment.TickCount64 / 1000.0;
            _titleBox.Text = string.Empty;
            _editingTime = false;
            _minuteBox.Visibility = Visibility.Collapsed;
            _minuteText.Visibility = Visibility.Visible;
        }
        _timer = newTimer;
        _readonlyTimer = readonlyTimer;
        _hasPersistent = hasPersistent;
        _readonlyLayer.Visibility = readonlyTimer is null ? Visibility.Collapsed : Visibility.Visible;
        _glass.ShowStroke = true;
        _draftProgress = -1;
        SetDraftProgress(draftProgress);
        Refresh();
    }

    /// <summary>
    /// 常驻胶囊里草稿层与只读层的交叉淡化：1 = 草稿内容，0 = 只读内容。
    /// 玻璃只有一份，两层只做 alpha，避免材质叠加变浓。
    /// </summary>
    public void SetDraftProgress(double progress)
    {
        var clamped = Math.Clamp(progress, 0, 1);
        if (Math.Abs(clamped - _draftProgress) < 0.0005)
        {
            return;
        }
        _draftProgress = clamped;
        _readonlyLayer.Opacity = 1 - _draftProgress;
        _draftLayer.Opacity = _hasPersistent ? _draftProgress : 1;
        _draftLayer.IsHitTestVisible = !_hasPersistent || _draftProgress > 0.6;
    }

    public void Refresh()
    {
        if (_readonlyTimer is not null)
        {
            _readonlyTitle.Text = _readonlyTimer.DisplayTitle;
            _readonlyMinutes.Text = Loc.T("%lld min", Math.Max(1, (int)(_readonlyTimer.Duration / 60)));
        }

        var timer = _timer;
        if (timer is null)
        {
            return;
        }

        var minutes = _stretchMinutes ?? Math.Max(1, (int)(timer.Duration / 60));
        _minuteText.Text = Loc.T("%lld min", minutes);
        if (!_editingTime)
        {
            _minuteText.Visibility = Visibility.Visible;
            _minuteBox.Visibility = Visibility.Collapsed;
        }

        var fireTime = _stretchMinutes.HasValue
            ? DateTime.Now.AddMinutes(minutes)
            : timer.FireDate.ToLocalTime();
        _subtitle.Text = "· " + fireTime.ToString("HH:mm", CultureInfo.InvariantCulture);
        // 窗口每帧写 Width，ActualWidth 要等一轮布局才有值；优先用 Width。
        var currentWidth = !double.IsNaN(Width) && Width > 0 ? Width : ActualWidth;
        var showSubtitle = !_editing && !AppSettings.Shared.DisplayFullText
            && currentWidth >= DMDesign.StretchSubtitleMinWidth;
        _subtitle.Visibility = showSubtitle ? Visibility.Visible : Visibility.Collapsed;

        _fullTextTitle.Text = timer.DisplayTitle;
        _fullTextTitle.Visibility = !_editing && AppSettings.Shared.DisplayFullText
            ? Visibility.Visible
            : Visibility.Collapsed;

        var isTask = timer.Mode == TimerMode.Task;
        var target = isTask ? 1.0 : 0.0;
        if (Math.Abs(_modeTween.To - target) > 0.01 || !_modeTween.Active && Math.Abs(_modeProgress - target) > 0.01)
        {
            var now = Environment.TickCount64 / 1000.0;
            _modeTween.Begin(_modeProgress, target, 0.34, 0.2, 1.35, 0.5, 1, now);
        }

        if (_editingTime)
        {
            UpdatePreview();
        }
    }

    public void SetPinch(double pinch)
    {
        Pinch = pinch;
        _glass.SetPinch(pinch);
    }

    public void SetStretchDisplay(int? minutes, double dx)
    {
        _stretchMinutes = minutes;
        _stretchDx = dx;
        Refresh();
    }

    public void SetEditing(bool editing)
    {
        if (_editing == editing)
        {
            return;
        }
        _editing = editing;
        _titleBox.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        _titleBox.Text = editing
            ? (_timer?.HasLegacyPlaceholderTitle == true ? string.Empty : _timer?.Title ?? string.Empty)
            : _titleBox.Text;
        _titleBox.PlaceholderText = Loc.T(_timer?.Mode == TimerMode.Task ? "Task..." : "Reminder...");
        _handle.Visibility = editing ? Visibility.Collapsed : Visibility.Visible;
        _submitButton.Visibility = editing ? Visibility.Visible : Visibility.Collapsed;
        _fullTextTitle.Visibility = !editing && AppSettings.Shared.DisplayFullText
            ? Visibility.Visible
            : Visibility.Collapsed;
        _timeBlock.Background = new SolidColorBrush(editing
            ? Color.FromArgb(26, 255, 255, 255)
            : Colors.Transparent);
        if (!editing)
        {
            _editingTime = false;
            _minuteText.Visibility = Visibility.Visible;
            _minuteBox.Visibility = Visibility.Collapsed;
            _preview.Visibility = Visibility.Collapsed;
        }
        else
        {
            DispatcherQueue.TryEnqueue(() =>
            {
                _titleBox.Focus(FocusState.Programmatic);
                _titleBox.SelectionStart = _titleBox.Text.Length;
            });
        }
        EditingChanged?.Invoke(editing);
        Refresh();
    }

    public void FocusTitle()
    {
        if (!_editing)
        {
            return;
        }
        DispatcherQueue.TryEnqueue(() => _titleBox.Focus(FocusState.Programmatic));
    }

    private void RequestEdit()
    {
        EditRequested?.Invoke();
    }

    private void ToggleMode()
    {
        if (_timer is null)
        {
            return;
        }
        var next = _timer.Mode == TimerMode.Task ? TimerMode.Reminder : TimerMode.Task;
        TimerManager.Shared.SetMode(_timer.Id, next);
        if (AppSettings.Shared.HapticFeedback)
        {
            Haptics.Tick();
        }
        RunSweep(forward: next == TimerMode.Task);
        Refresh();
    }

    private void RunSweep(bool forward)
    {
        if (ActualWidth > 0)
        {
            _sweep.Width = Math.Max(22, DMDesign.TimeBlockHeight * 2.2);
        }
        _sweep.Opacity = 1;
        var now = Environment.TickCount64 / 1000.0;
        _sweepTween.Begin(forward ? 0 : 1, forward ? 1 : 0, DMDesign.SweepDuration,
            0.42, 0, 0.58, 1, now);
    }

    private void BeginTimeEdit()
    {
        if (_timer is null)
        {
            return;
        }
        _editingTime = true;
        _minuteBox.Text = (_stretchMinutes ?? Math.Max(1, (int)(_timer.Duration / 60))).ToString();
        _minuteText.Visibility = Visibility.Collapsed;
        _minuteBox.Visibility = Visibility.Visible;
        _preview.Visibility = Visibility.Visible;
        UpdatePreview();
        DispatcherQueue.TryEnqueue(() =>
        {
            _minuteBox.Focus(FocusState.Programmatic);
            _minuteBox.SelectionStart = _minuteBox.Text.Length;
        });
    }

    private void CommitTimeEdit()
    {
        if (!_editingTime)
        {
            return;
        }
        _editingTime = false;
        _minuteText.Visibility = Visibility.Visible;
        _minuteBox.Visibility = Visibility.Collapsed;
        _preview.Visibility = Visibility.Collapsed;
        if (_timer is null)
        {
            return;
        }
        var parsed = int.TryParse(_minuteBox.Text, out var value)
            ? Math.Clamp(value, 1, DMDesign.MaxManualMinutes)
            : Math.Max(1, (int)(_timer.Duration / 60));
        if (parsed != (int)(_timer.Duration / 60))
        {
            TimerManager.Shared.UpdateDuration(_timer.Id, parsed);
        }
        Refresh();
        if (_editing)
        {
            DispatcherQueue.TryEnqueue(() => _titleBox.Focus(FocusState.Programmatic));
        }
    }

    private void UpdatePreview()
    {
        var minutes = int.TryParse(_minuteBox.Text, out var value)
            ? Math.Max(1, value)
            : Math.Max(1, (int)((_timer?.Duration ?? 60) / 60));
        _previewText.Text = DateTime.Now.AddMinutes(minutes).ToString("HH:mm", CultureInfo.InvariantCulture);
    }

    public void ApplyAppearance()
    {
        var frozen = AppSettings.Shared.WidgetEffect == WidgetEffect.FrozenBlur;
        _glass.SetTintBoost(frozen ? DMDesign.FrozenGlassTintBoost : 0);
        _previewGlass.SetTintBoost(frozen ? DMDesign.FrozenGlassTintBoost : 0);
    }

    /// <summary>每帧推进图标 / 光扫补间；返回是否有变化。</summary>
    public bool Advance(double now)
    {
        var changed = false;
        if (_modeTween.Active && _modeTween.Update(now, out var p))
        {
            _modeProgress = p;
            _clockIcon.Opacity = Math.Clamp(1 - p, 0, 1);
            _clockTransform.ScaleX = _clockTransform.ScaleY = 1 - 0.55 * p;
            _clockTransform.Rotation = -75 * p;
            _checkIcon.Opacity = Math.Clamp(p, 0, 1);
            var scale = 0.45 + 0.55 * p;
            _checkTransform.ScaleX = _checkTransform.ScaleY = scale;
            _checkTransform.Rotation = 75 * (1 - p);
            changed = true;
        }

        if (_sweepTween.Active && _sweepTween.Update(now, out var u))
        {
            var width = Math.Max(1, _timeBlock.ActualWidth);
            var band = Math.Max(22, width * DMDesign.SweepBandRatio);
            _sweep.Width = band;
            _sweepTransforms.Item2.X = u * (width + band) - band;
            if (!_sweepTween.Active)
            {
                _sweep.Opacity = 0;
            }
            changed = true;
        }
        return changed;
    }
}
