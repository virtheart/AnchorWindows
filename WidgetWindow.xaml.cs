using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using AnchorWindows.Controls;
using AnchorWindows.DesignSystem;
using AnchorWindows.Model;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.Graphics;
using Windows.UI;
using WinRT.Interop;
using Colors = Microsoft.UI.Colors;

namespace AnchorWindows;

/// <summary>
/// 桌面浮窗（对标 Mac WidgetWindowController）：窗口固定 800x106，无边框 / 透明 /
/// 不占任务栏 / 始终置顶。控件按 Mac WidgetRootView 的公式逐帧算位置，
/// 玻璃用窗口截屏做背景，拖拽 / 点击 / 拉伸由窗口统一判定。
/// </summary>
public sealed partial class WidgetWindow : Window
{
    private const int SwHide = 0;
    private const int SwShowNoActivate = 4;
    private const int DwmWindowCornerPreference = 33;
    private const int DwmBorderColor = 34;
    private const int DwmCornerDoNotRound = 1;
    private const int DwmColorNone = unchecked((int)0xFFFFFFFE);
    private const double DragThreshold = 4;

    private enum PendingAction
    {
        None,
        Create,
        CloseDraft,
        PauseRing,
        DeleteRing,
        TapPill,
    }

    private readonly AppSettings _settings = AppSettings.Shared;
    private readonly TimerManager _timers = TimerManager.Shared;
    private readonly nint _hwnd;
    private readonly TransparentWindow _transparent;
    private readonly WidgetCaptureService _capture;

    private readonly ScaleTransform _rootScale = new();
    private readonly ScaleTransform _plusScale = new()
    {
        CenterX = DMDesign.WidgetWidth / 2,
        CenterY = DMDesign.WidgetHeight / 2,
    };
    private readonly ScaleTransform _pillScale = new() { CenterX = 0.5, CenterY = 0.5 };

    private Grid _root = null!;
    private StackPanel _row = null!;
    private Canvas _overlay = null!;
    private Grid _buttonSlot = null!;
    private Grid _plusButton = null!;
    private Grid _closeSlot = null!;
    private GlassSurface _closeGlass = null!;
    private PillView _pill = null!;
    private Grid _stretchRing = null!;
    private TextBlock _stretchText = null!;
    private Grid _tooltip = null!;
    private GlassSurface _tooltipGlass = null!;
    private Grid _tooltipContent = null!;
    private TextBlock _tooltipTitle = null!;
    private TextBlock _tooltipTime = null!;
    private TextBlock _tooltipMeasure = null!;
    private Border _message = null!;
    private TextBlock _messageText = null!;
    private DispatcherQueueTimer? _messageTimer;
    private DispatcherQueueTimer? _frozenTimer;

    private readonly Dictionary<Guid, CountdownRing> _rings = new();
    private TimerReminder? _displayedDraft;
    private Guid? _attachedPillId;
    private Guid? _attachedReadonlyId;
    private bool _attachedPersistent;
    private string? _shownMessage;

    private readonly Tween _expandTween = new();
    private readonly Tween _arcTween = new();
    private readonly Tween _stretchTween = new();
    private readonly Tween _pressTween = new();
    private readonly Tween _messageTween = new();

    private double _expand;
    private double _arcProgress = 1;
    private double _arcAmplitude;
    private double _plusPress = 1;
    private double _messageOpacity;
    private bool _messageTargetVisible;
    private double? _stretchDx;
    private int? _stretchMinutes;
    private Guid? _hoveredRingId;
    private bool _tooltipArrowUp = true;
    private double _tooltipTailX;
    private bool _isClosing;
    private bool _loaded;
    private bool _placedOnce;
    private string? _placedMonitor;
    private bool _allowClose;
    private bool _layoutDirty = true;

    private bool _pressed;
    private bool _dragging;
    private bool _canDrag;
    private PendingAction _pending;
    private Guid? _pendingTimerId;
    private NativePoint _pressCursor;
    private PointInt32 _windowOrigin;

    public event Action? SettingsRequested;
    public event Action? HistoryRequested;
    public event Action? QuitRequested;

    public WidgetWindow()
    {
        InitializeComponent();
        _hwnd = WindowNative.GetWindowHandle(this);
        Title = "Anchor";
        ApplyWindowChrome();

        _transparent = TransparentWindow.Apply(this);
        ScreenCapture.ExcludeFromCapture(_hwnd);

        RootHost.Background = new SolidColorBrush(Colors.Transparent);
        RootHost.UseSystemFocusVisuals = false;
        RootHost.FocusVisualPrimaryThickness = new Thickness(0);
        RootHost.FocusVisualSecondaryThickness = new Thickness(0);

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.SetBorderAndTitleBar(false, false);
            presenter.IsResizable = false;
            presenter.IsMaximizable = false;
            presenter.IsMinimizable = false;
            presenter.IsAlwaysOnTop = true;
            presenter.PreferredMinimumWidth = 1;
            presenter.PreferredMinimumHeight = 1;
        }
        AppWindow.IsShownInSwitchers = false;
        AppWindow.Closing += OnClosing;

        BuildTree();

        _displayedDraft = _timers.Draft;
        _expand = _displayedDraft is null ? 0 : 1;
        _arcProgress = 1;

        SyncRings();
        SyncPillContent();
        ApplyRootScale();
        ResizeContainer();
        ApplyWindowPosition(force: true);
        ApplyGlassAppearance();
        ApplyLayout();
        UpdateMessage();

        RootHost.Loaded += OnRootLoaded;
        Activated += OnActivated;
        Closed += OnClosed;

        _settings.PropertyChanged += OnSettingsPropertyChanged;
        _settings.LayoutChanged += OnLayoutChanged;
        _timers.Changed += OnTimersChanged;

        RootHost.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPointerPressed), true);
        RootHost.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnPointerMoved), true);
        RootHost.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnPointerReleased), true);
        RootHost.AddHandler(UIElement.PointerCanceledEvent, new PointerEventHandler(OnPointerReleased), true);
        RootHost.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(OnPointerCaptureLost), true);
        RootHost.AddHandler(UIElement.RightTappedEvent, new RightTappedEventHandler(OnRightTapped), true);

        _pill.EditRequested += () =>
        {
            Activate();
            _pill.SetEditing(true);
            _pill.FocusTitle();
        };
        _pill.StretchMoved += OnStretchMoved;
        _pill.StretchTick += OnStretchTick;
        _pill.StretchEnded += OnStretchEnded;

        CompositionTarget.Rendering += OnRendering;

        _capture = new WidgetCaptureService(AppWindow, _hwnd);
        _capture.Updated += OnCaptureUpdated;
    }

    // ------------------------------------------------------------------ 构建

    private void BuildTree()
    {
        _root = new Grid
        {
            Width = DMDesign.ContainerWidth,
            Height = DMDesign.ContainerHeight,
            Background = new SolidColorBrush(Colors.Transparent),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _rootScale,
        };
        RootHost.Children.Add(_root);

        _row = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _root.Children.Add(_row);

        _buttonSlot = new Grid
        {
            Width = DMDesign.WidgetWidth,
            Height = DMDesign.WidgetHeight,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _row.Children.Add(_buttonSlot);

        _plusButton = BuildPlusButton();
        _buttonSlot.Children.Add(_plusButton);

        _closeSlot = BuildCloseButton();
        _buttonSlot.Children.Add(_closeSlot);

        _pill = new PillView
        {
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _pillScale,
            Visibility = Visibility.Collapsed,
        };
        _row.Children.Add(_pill);

        _overlay = new Canvas
        {
            Width = DMDesign.ContainerWidth,
            Height = DMDesign.ContainerHeight,
            IsHitTestVisible = false,
        };
        _root.Children.Add(_overlay);

        BuildStretchRing();
        BuildTooltip();
        BuildMessage();
    }

    private Grid BuildPlusButton()
    {
        var grid = new Grid
        {
            Width = DMDesign.WidgetWidth,
            Height = DMDesign.WidgetHeight,
            Background = new SolidColorBrush(Colors.Transparent),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = _plusScale,
        };

        grid.Children.Add(new Border
        {
            Width = DMDesign.WidgetWidth,
            Height = DMDesign.WidgetHeight,
            CornerRadius = new CornerRadius(DMDesign.WidgetCornerRadius),
            Background = new SolidColorBrush(DMDesign.WidgetFill),
        });

        var plus = new Grid
        {
            Width = DMDesign.PlusSize,
            Height = DMDesign.PlusSize,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        plus.Children.Add(new Border
        {
            Width = DMDesign.PlusSize,
            Height = 1.2,
            CornerRadius = new CornerRadius(0.6),
            Background = new SolidColorBrush(Colors.White),
        });
        plus.Children.Add(new Border
        {
            Width = 1.2,
            Height = DMDesign.PlusSize,
            CornerRadius = new CornerRadius(0.6),
            Background = new SolidColorBrush(Colors.White),
        });
        grid.Children.Add(plus);

        VisualShadow.AttachFixed(grid, DMDesign.WidgetWidth, DMDesign.WidgetHeight,
            DMDesign.ShadowColor.A / 255.0, DMDesign.ShadowRadius, DMDesign.ShadowY, compositor =>
        {
            var rounded = compositor.CreateRoundedRectangleGeometry();
            rounded.Size = new Vector2((float)DMDesign.WidgetWidth, (float)DMDesign.WidgetHeight);
            rounded.CornerRadius = new Vector2((float)DMDesign.WidgetCornerRadius,
                (float)DMDesign.WidgetCornerRadius);
            return rounded;
        });
        return grid;
    }

    private Grid BuildCloseButton()
    {
        var grid = new Grid
        {
            Width = DMDesign.CloseWidth,
            Height = DMDesign.CloseHeight,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Colors.Transparent),
            Visibility = Visibility.Collapsed,
        };

        _closeGlass = new GlassSurface
        {
            UseBone = false,
            CornerRadiusOverride = DMDesign.CloseCornerRadius,
        };
        _closeGlass.ApplyShadow(DMDesign.GlassShadow.A / 255.0,
            DMDesign.GlassShadowRadius);
        grid.Children.Add(_closeGlass);

        grid.Children.Add(new Path
        {
            Width = 10.5,
            Height = 10.5,
            Stroke = new SolidColorBrush(Colors.White),
            StrokeThickness = 1.1,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Data = XGeometry(0.5, 0.5, 10, 10, 10, 0.5, 0.5, 10),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        });
        return grid;
    }

    private void BuildStretchRing()
    {
        _stretchRing = new Grid
        {
            Width = DMDesign.RingDiameter,
            Height = DMDesign.RingDiameter,
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };
        _stretchRing.Children.Add(new Ellipse
        {
            Fill = new SolidColorBrush(Color.FromArgb(89, 0, 0, 0)),
        });
        _stretchRing.Children.Add(new Ellipse
        {
            Width = DMDesign.RingDiameter - 2,
            Height = DMDesign.RingDiameter - 2,
            Stroke = new SolidColorBrush(Color.FromArgb(230, 255, 255, 255)),
            StrokeThickness = 2,
        });
        _stretchText = new TextBlock
        {
            FontSize = 10,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Colors.White),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _stretchRing.Children.Add(_stretchText);
        VisualShadow.AttachFixed(_stretchRing, DMDesign.RingDiameter, DMDesign.RingDiameter,
            0.35, 6, 2, compositor =>
        {
            var ellipse = compositor.CreateEllipseGeometry();
            ellipse.Center = new Vector2((float)(DMDesign.RingDiameter / 2),
                (float)(DMDesign.RingDiameter / 2));
            ellipse.Radius = new Vector2((float)(DMDesign.RingDiameter / 2),
                (float)(DMDesign.RingDiameter / 2));
            return ellipse;
        });
        Canvas.SetLeft(_stretchRing, DMDesign.ContainerWidth / 2 - DMDesign.RingDiameter / 2);
        Canvas.SetTop(_stretchRing, 5);
        _overlay.Children.Add(_stretchRing);
    }

    private void BuildTooltip()
    {
        _tooltip = new Grid
        {
            Visibility = Visibility.Collapsed,
            IsHitTestVisible = false,
        };

        _tooltipGlass = new GlassSurface
        {
            ShowStroke = false,
            CustomClip = (width, height, compositor) =>
            {
                using var canvas = RubberPath.TooltipGeometry(width, height, _tooltipArrowUp,
                    DMDesign.TooltipRadius, DMDesign.TooltipTailWidth,
                    DMDesign.TooltipTailHeight, _tooltipTailX);
                return compositor.CreatePathGeometry(new CompositionPath(canvas));
            },
        };
        _tooltipGlass.ApplyShadow(0.35, 6, 2);
        _tooltip.Children.Add(_tooltipGlass);

        _tooltipContent = new Grid
        {
            ColumnSpacing = 6,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
        };
        _tooltipContent.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _tooltipContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _tooltipContent.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _tooltipTitle = new TextBlock
        {
            FontSize = DMDesign.TooltipFontSize,
            FontWeight = FontWeights.Medium,
            Foreground = new SolidColorBrush(Colors.White),
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(_tooltipTitle, 0);
        _tooltipContent.Children.Add(_tooltipTitle);

        var dot = new TextBlock
        {
            Text = "·",
            FontSize = DMDesign.TooltipFontSize,
            FontWeight = FontWeights.Medium,
            Foreground = new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(dot, 1);
        _tooltipContent.Children.Add(dot);

        _tooltipTime = new TextBlock
        {
            FontSize = DMDesign.TooltipFontSize,
            FontWeight = FontWeights.Medium,
            Foreground = new SolidColorBrush(Color.FromArgb(224, 255, 255, 255)),
            VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(_tooltipTime, 2);
        _tooltipContent.Children.Add(_tooltipTime);

        _tooltip.Children.Add(_tooltipContent);
        _overlay.Children.Add(_tooltip);

        // 只用于量文本宽度（宽度决定气泡尺寸，与 Mac 的 NSString.size 一致）
        _tooltipMeasure = new TextBlock
        {
            FontSize = DMDesign.TooltipFontSize,
            FontWeight = FontWeights.Medium,
            Opacity = 0,
            IsHitTestVisible = false,
        };
        _overlay.Children.Add(_tooltipMeasure);
    }

    private void BuildMessage()
    {
        _messageText = new TextBlock
        {
            FontSize = 11,
            FontWeight = FontWeights.Medium,
            Foreground = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)),
            TextWrapping = TextWrapping.NoWrap,
        };
        _message = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 5, 10, 5),
            Visibility = Visibility.Collapsed,
            Opacity = 0,
            IsHitTestVisible = false,
            Child = _messageText,
        };
        _overlay.Children.Add(_message);
    }

    // ------------------------------------------------------------------ 生命周期

    private void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        if (_loaded)
        {
            return;
        }
        _loaded = true;
        App.Log($"root {RootHost.ActualWidth}x{RootHost.ActualHeight} focus={RootHost.FocusState} children={RootHost.Children.Count}");
        var focused = Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(_root.XamlRoot);
        App.Log("focused=" + (focused?.GetType().FullName ?? "null"));
        ApplyWindowChrome();
        var chromeTimer = DispatcherQueue.CreateTimer();
        chromeTimer.Interval = TimeSpan.FromMilliseconds(600);
        chromeTimer.IsRepeating = false;
        chromeTimer.Tick += (_, _) =>
        {
            chromeTimer.Stop();
            ApplyWindowChrome();
        };
        chromeTimer.Start();
        ResizeContainer();
        ApplyWindowPosition(force: true);
        ApplyLayout();
        RestartCapture();
        if (_root.XamlRoot is not null)
        {
            _root.XamlRoot.Changed += OnXamlRootChanged;
        }
    }

    private void OnXamlRootChanged(XamlRoot sender, XamlRootChangedEventArgs args)
    {
        ResizeContainer();
        ApplyWindowPosition(force: true);
        ScheduleFrozenCapture();
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState != WindowActivationState.Deactivated)
        {
            return;
        }
        if (_settings.CollapseOnFocusLoss && _pill.IsEditing)
        {
            _pill.SetEditing(false);
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        CompositionTarget.Rendering -= OnRendering;
        _settings.PropertyChanged -= OnSettingsPropertyChanged;
        _settings.LayoutChanged -= OnLayoutChanged;
        _timers.Changed -= OnTimersChanged;
        _messageTimer?.Stop();
        _frozenTimer?.Stop();
        _capture.Updated -= OnCaptureUpdated;
        _capture.Dispose();
        _transparent.Dispose();
    }

    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose)
        {
            return;
        }
        args.Cancel = true;
        HideWidget();
    }

    // ------------------------------------------------------------------ 显隐 / 摆放

    public bool IsWidgetVisible { get; private set; }

    public void ShowWidget()
    {
        ShowWindow(_hwnd, SwShowNoActivate);
        IsWidgetVisible = true;
        ResizeContainer();
        ApplyWindowPosition(force: false);
        RestartCapture();
    }

    public void HideWidget()
    {
        ShowWindow(_hwnd, SwHide);
        IsWidgetVisible = false;
        _capture.Stop();
        _frozenTimer?.Stop();
    }

    public void SetVisible(bool visible)
    {
        if (visible)
        {
            ShowWidget();
        }
        else
        {
            HideWidget();
        }
    }

    /// <summary>失焦 / 提交后收起编辑态（不隐藏窗口）。</summary>
    public void CollapseEditing()
    {
        if (_pill.IsEditing)
        {
            _pill.SetEditing(false);
        }
    }

    public void CloseForExit()
    {
        _allowClose = true;
        Close();
    }

    private void ResizeContainer()
    {
        var scale = ScreenCapture.DpiScale(_hwnd);
        AppWindow.Resize(new SizeInt32(
            Math.Max(1, (int)Math.Round(DMDesign.ContainerWidth * scale)),
            Math.Max(1, (int)Math.Round(DMDesign.ContainerHeight * scale))));
    }

    private void ApplyWindowPosition(bool force)
    {
        var size = AppWindow.Size;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }

        var scale = ScreenCapture.DpiScale(_hwnd);
        var monitor = Monitors.Find(_settings.MonitorName, _hwnd);
        var x = monitor.Left + (monitor.Width - size.Width) / 2;
        var topY = monitor.Top + (int)Math.Round(14 * scale);
        var bottomY = monitor.Bottom - (int)Math.Round(14 * scale) - size.Height;

        var y = topY;
        switch (_settings.WidgetPosition)
        {
            case WidgetPosition.Top:
                y = topY;
                break;
            case WidgetPosition.Bottom:
                y = bottomY;
                break;
            default:
                var keep = !force
                    && _placedOnce
                    && string.Equals(_placedMonitor, monitor.DeviceName, StringComparison.OrdinalIgnoreCase)
                    && IsOnMonitor(monitor, scale);
                if (keep)
                {
                    return;
                }
                y = topY;
                break;
        }

        AppWindow.Move(new PointInt32(x, y));
        _placedOnce = true;
        _placedMonitor = monitor.DeviceName;
        ScheduleFrozenCapture();
    }

    private bool IsOnMonitor(MonitorArea monitor, double scale)
    {
        var position = AppWindow.Position;
        var size = AppWindow.Size;
        var overlapX = Math.Min(position.X + size.Width, monitor.Right) - Math.Max(position.X, monitor.Left);
        var overlapY = Math.Min(position.Y + size.Height, monitor.Bottom) - Math.Max(position.Y, monitor.Top);
        return overlapX > 40 * scale && overlapY > 20 * scale;
    }

    private bool IsWindowInUpperHalf()
    {
        var monitor = Monitors.ForWindow(_hwnd);
        var center = AppWindow.Position.Y + AppWindow.Size.Height / 2;
        return center < monitor.CenterY;
    }

    // ------------------------------------------------------------------ 状态同步

    private TimerReminder? PillTimer
    {
        get
        {
            var draft = _displayedDraft;
            if (draft is null)
            {
                return null;
            }
            return _timers.Active.FirstOrDefault(t => t.Id == draft.Id) ?? draft;
        }
    }

    private void OnTimersChanged()
    {
        SyncDraftState();
        SyncRings();
        SyncPillContent();
        UpdateMessage();
        _layoutDirty = true;
        if (_settings.WidgetEffect == WidgetEffect.FrozenBlur)
        {
            ScheduleFrozenCapture();
        }
    }

    private void SyncDraftState()
    {
        var draft = _timers.Draft;
        if (draft is not null)
        {
            if (_displayedDraft?.Id == draft.Id)
            {
                return;
            }

            _displayedDraft = draft;
            _isClosing = false;
            var hasRings = _timers.Rings.Count > 0;
            _arcProgress = 0;
            _arcAmplitude = hasRings ? DMDesign.RingArcLift : 0;
            if (_loaded)
            {
                var now = Now;
                _expandTween.Begin(_expand, 1, DMDesign.ExpandDuration,
                    DMDesign.ExpandX1, DMDesign.ExpandY1, DMDesign.ExpandX2, DMDesign.ExpandY2, now);
                if (hasRings)
                {
                    _arcTween.Begin(0, 1, DMDesign.ArcDuration,
                        DMDesign.ArcX1, DMDesign.ArcY1, DMDesign.ArcX2, DMDesign.ArcY2, now);
                }
            }
            else
            {
                _expand = 1;
                _arcProgress = 1;
            }
            return;
        }

        if (_displayedDraft is null || _isClosing)
        {
            return;
        }

        _isClosing = true;
        _pill.SetEditing(false);
        _stretchDx = null;
        _stretchMinutes = null;
        _stretchTween.Jump(0);
        _pill.SetStretchDisplay(null, 0);
        if (_loaded)
        {
            _expandTween.Begin(_expand, 0, DMDesign.CloseDuration,
                DMDesign.CloseX1, DMDesign.CloseY1, DMDesign.CloseX2, DMDesign.CloseY2, Now);
        }
        else
        {
            _expand = 0;
        }
    }

    private void FinalizeCloseIfNeeded()
    {
        if (!_isClosing || _expandTween.Active || _expand > 0.001)
        {
            return;
        }
        if (_timers.Draft is not null)
        {
            return;
        }

        _displayedDraft = null;
        _isClosing = false;
        _arcAmplitude = 0;
        _arcProgress = 1;
        SyncPillContent();
        _layoutDirty = true;
    }

    private void SyncRings()
    {
        var rings = _timers.Rings;
        var live = new HashSet<Guid>();
        foreach (var timer in rings)
        {
            live.Add(timer.Id);
        }

        foreach (var id in _rings.Keys.Where(id => !live.Contains(id)).ToList())
        {
            if (_row.Children.IndexOf(_rings[id]) >= 0)
            {
                _row.Children.Remove(_rings[id]);
            }
            _rings.Remove(id);
        }

        var slot = 1;
        foreach (var timer in rings)
        {
            if (!_rings.TryGetValue(timer.Id, out var ring))
            {
                ring = new CountdownRing();
                // 对标 Mac：圆环与前方元素恒为 elementGap，不随展开进度缩放，
                // 否则无草稿时「+」会和已提交圆环贴死。
                ring.Margin = new Thickness(DMDesign.ElementGap, 0, 0, 0);
                ring.HoverChanged += OnRingHoverChanged;
                _rings[timer.Id] = ring;
            }

            if (_row.Children.IndexOf(ring) < 0)
            {
                _row.Children.Insert(slot, ring);
            }
            else
            {
                var current = _row.Children.IndexOf(ring);
                if (current != slot)
                {
                    _row.Children.Remove(ring);
                    _row.Children.Insert(slot, ring);
                }
            }
            slot++;

            ring.Update(timer, _timers.Now);
        }

        if (_hoveredRingId is Guid hovered && !live.Contains(hovered))
        {
            _hoveredRingId = null;
        }
        UpdateTooltip();
    }

    private void SyncPillContent()
    {
        var rings = _timers.Rings;
        var readonlyTimer = _settings.DisplayFullText ? rings.FirstOrDefault() : null;
        var hasPersistent = readonlyTimer is not null;
        var pillTimer = PillTimer;
        var capsule = pillTimer ?? readonlyTimer;
        var isNewDraft = _attachedPillId != pillTimer?.Id;

        if (isNewDraft
            || _attachedReadonlyId != readonlyTimer?.Id
            || _attachedPersistent != hasPersistent)
        {
            _attachedPillId = pillTimer?.Id;
            _attachedReadonlyId = readonlyTimer?.Id;
            _attachedPersistent = hasPersistent;
            _pill.Attach(pillTimer, readonlyTimer, hasPersistent, DraftProgress);
            if (isNewDraft && pillTimer is not null)
            {
                // Mac 端新建草稿默认停在非编辑态：显示时间块 + 标题 + 「|||」手柄，
                // 点胶囊空白 / 图标 / 分钟数才进入编辑，拉伸手柄松手后才进入编辑。
                _pill.SetEditing(false);
            }
        }
        else
        {
            _pill.Refresh();
        }

        _pill.Visibility = capsule is null ? Visibility.Collapsed : Visibility.Visible;
        _layoutDirty = true;
    }

    // ------------------------------------------------------------------ 布局（Mac WidgetRootView 公式）

    private double E => Math.Max(0, _expand);

    private double DraftProgress => Math.Clamp(E, 0, 1);

    private double PillFactor => _isClosing ? Math.Pow(Math.Clamp(E, 0, 1), 3) : E;

    private static double Now => Environment.TickCount64 / 1000.0;

    private void ApplyLayout()
    {
        var e = E;
        var pillFactor = PillFactor;
        var draftProgress = DraftProgress;
        var pillTimer = PillTimer;
        var readonlyTimer = _settings.DisplayFullText ? _timers.Rings.FirstOrDefault() : null;
        var hasPersistent = readonlyTimer is not null;
        var capsuleTimer = pillTimer ?? readonlyTimer;

        double draftWidth = 0;
        if (capsuleTimer is not null)
        {
            var minutes = (int)(capsuleTimer.Duration / 60);
            var editing = _pill.IsEditing || (_isClosing && pillTimer is not null);
            var baseWidth = editing
                ? DMDesign.PillWidthEditing + (minutes >= 10 ? 10 : 0)
                : (_settings.DisplayFullText ? DMDesign.PillWidthEditing : DMDesign.PillWidthRunning);
            var extra = _stretchDx.HasValue ? DMDesign.StretchWidthFactor * _stretchDx.Value : 0;
            draftWidth = baseWidth + extra;
        }

        double capsuleWidth = 0;
        if (capsuleTimer is not null)
        {
            capsuleWidth = hasPersistent
                ? DMDesign.PillWidthFullText + (draftWidth - DMDesign.PillWidthFullText) * draftProgress
                : draftWidth * pillFactor;
        }
        capsuleWidth = Math.Max(0, capsuleWidth);

        var leading = hasPersistent ? DMDesign.ElementGap : DMDesign.ElementGap * pillFactor;
        var pinch = _stretchDx.HasValue
            ? Math.Min(DMDesign.StretchMaxPinch, _stretchDx.Value / DMDesign.StretchPinchDivisor)
            : 0;
        var appear = hasPersistent ? 1 : Math.Clamp(pillFactor, 0, 1);
        var pillScale = hasPersistent ? 1 : 0.62 + 0.38 * appear;
        var pillOpacity = hasPersistent ? 1 : Math.Min(1, pillFactor * 3);
        var contentOpacity = hasPersistent
            ? 1
            : Math.Clamp((appear - 0.30) / 0.70, 0, 1);
        var contentScale = 0.90 + 0.10 * contentOpacity;

        _pill.Width = capsuleWidth;
        _pill.Margin = new Thickness(leading, 0, 0, 0);
        _pill.Opacity = Math.Clamp(pillOpacity, 0, 1);
        _pillScale.ScaleX = pillScale;
        _pillScale.ScaleY = pillScale;
        _pill.SetContentAppearance(contentOpacity, contentScale);
        _pill.SetPinch(pinch);
        _pill.SetDraftProgress(draftProgress);

        _plusButton.Opacity = Math.Clamp(1 - e * 2.6, 0, 1);
        var plusScale = (1 - 0.10 * e) * _plusPress;
        _plusScale.ScaleX = plusScale;
        _plusScale.ScaleY = plusScale;
        _plusButton.IsHitTestVisible = e < 0.05;

        var showClose = pillTimer is not null;
        _closeSlot.Visibility = showClose ? Visibility.Visible : Visibility.Collapsed;
        _closeSlot.Opacity = Math.Clamp(e * 2.6, 0, 1);
        _closeSlot.IsHitTestVisible = e > 0.55;

        var u = Math.Clamp(_arcProgress, 0, 1);
        var lift = -_arcAmplitude * 4 * u * (1 - u);
        foreach (var ring in _rings.Values)
        {
            if (ring.RenderTransform is not TranslateTransform transform)
            {
                transform = new TranslateTransform();
                ring.RenderTransform = transform;
            }
            transform.Y = lift;
        }

        if (_stretchMinutes.HasValue)
        {
            _stretchRing.Visibility = Visibility.Visible;
            _stretchText.Text = _stretchMinutes.Value.ToString();
        }
        else
        {
            _stretchRing.Visibility = Visibility.Collapsed;
        }
    }

    // ------------------------------------------------------------------ 每帧

    private void OnRendering(object? sender, object e)
    {
        var now = Now;
        var changed = false;

        if (_expandTween.Active && _expandTween.Update(now, out var expand))
        {
            _expand = expand;
            changed = true;
        }
        if (_arcTween.Active && _arcTween.Update(now, out var arc))
        {
            _arcProgress = arc;
            changed = true;
        }
        if (_stretchTween.Active && _stretchTween.Update(now, out var stretch))
        {
            _stretchDx = stretch;
            _pill.SetStretchDisplay(null, stretch);
            if (!_stretchTween.Active)
            {
                _stretchDx = null;
            }
            changed = true;
        }
        if (_pressTween.Active && _pressTween.Update(now, out var press))
        {
            _plusPress = press;
            changed = true;
        }
        if (_messageTween.Active && _messageTween.Update(now, out var message))
        {
            _messageOpacity = message;
            _message.Opacity = message;
            if (!_messageTween.Active && !_messageTargetVisible)
            {
                _message.Visibility = Visibility.Collapsed;
            }
            changed = true;
        }
        if (_pill.Advance(now))
        {
            changed = true;
        }

        if (changed || _layoutDirty)
        {
            ApplyLayout();
            UpdateGlassPositions();
            _layoutDirty = false;
        }

        FinalizeCloseIfNeeded();
    }

    // ------------------------------------------------------------------ 指针 / 拖拽

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(RootHost);
        if (!point.Properties.IsLeftButtonPressed)
        {
            return;
        }

        var suppressed = WidgetInteraction.SuppressDrag;
        WidgetInteraction.SuppressDrag = false;

        _pressed = true;
        _dragging = false;
        _pending = PendingAction.None;
        _pendingTimerId = null;
        _canDrag = !suppressed;
        GetCursorPos(out _pressCursor);
        _windowOrigin = AppWindow.Position;

        if (suppressed)
        {
            return;
        }

        var source = e.OriginalSource as DependencyObject;
        var local = e.GetCurrentPoint(_root).Position;

        if (Contains(source, _closeSlot) && _closeSlot.IsHitTestVisible)
        {
            _pending = PendingAction.CloseDraft;
            _pendingTimerId = PillTimer?.Id;
            return;
        }

        if (Contains(source, _plusButton) && _plusButton.IsHitTestVisible)
        {
            _pending = PendingAction.Create;
            _pressTween.Begin(_plusPress, DMDesign.PressScale, DMDesign.CollapseDuration,
                DMDesign.CollapseX1, DMDesign.CollapseY1, DMDesign.CollapseX2, DMDesign.CollapseY2, Now);
            return;
        }

        foreach (var pair in _rings)
        {
            var ring = pair.Value;
            if (ring.ActualWidth <= 0)
            {
                continue;
            }
            var bounds = ring.TransformToVisual(_root)
                .TransformBounds(new Rect(0, 0, ring.ActualWidth, ring.ActualHeight));
            var badge = new Rect(bounds.Left + 23, bounds.Top - 6, 17, 17);
            if (ring.Hovered && badge.Contains(local))
            {
                _pending = PendingAction.DeleteRing;
                _pendingTimerId = pair.Key;
                return;
            }
            if (bounds.Contains(local))
            {
                _pending = PendingAction.PauseRing;
                _pendingTimerId = pair.Key;
                return;
            }
        }

        if (Contains(source, _pill))
        {
            _pending = PendingAction.TapPill;
        }
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressed)
        {
            return;
        }

        GetCursorPos(out var cursor);
        var scale = ScreenCapture.DpiScale(_hwnd);
        var dx = cursor.X - _pressCursor.X;
        var dy = cursor.Y - _pressCursor.Y;

        if (!_dragging)
        {
            if (!_canDrag || Math.Sqrt(dx * dx + dy * dy) < DragThreshold * scale)
            {
                return;
            }
            _dragging = true;
            RootHost.CapturePointer(e.Pointer);
        }

        var monitor = Monitors.ForWindow(_hwnd);
        var width = AppWindow.Size.Width;
        var height = AppWindow.Size.Height;
        var x = _windowOrigin.X + dx;
        var y = _windowOrigin.Y + dy;
        x = Math.Clamp(x, monitor.Left, Math.Max(monitor.Left, monitor.Right - width));
        y = Math.Clamp(y, monitor.Top - (int)Math.Round(scale), Math.Max(monitor.Top, monitor.Bottom - height));
        AppWindow.Move(new PointInt32(x, y));
    }

    private void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_pressed)
        {
            return;
        }

        _pressed = false;

        if (_pressTween.Active || Math.Abs(_plusPress - 1) > 0.001)
        {
            _pressTween.Begin(_plusPress, 1, DMDesign.CollapseDuration,
                DMDesign.CollapseX1, DMDesign.CollapseY1, DMDesign.CollapseX2, DMDesign.CollapseY2, Now);
        }

        if (_dragging)
        {
            _dragging = false;
            RootHost.ReleasePointerCapture(e.Pointer);
            _placedMonitor = Monitors.ForWindow(_hwnd).DeviceName;
            _placedOnce = true;
            ScheduleFrozenCapture();
            UpdateTooltip();
            return;
        }

        var action = _pending;
        var timerId = _pendingTimerId;
        _pending = PendingAction.None;
        _pendingTimerId = null;

        switch (action)
        {
            case PendingAction.Create:
                _timers.CreateDefault();
                break;
            case PendingAction.CloseDraft:
                if (timerId.HasValue)
                {
                    _timers.Delete(timerId.Value);
                }
                break;
            case PendingAction.PauseRing:
                if (timerId.HasValue)
                {
                    _timers.TogglePause(timerId.Value);
                }
                break;
            case PendingAction.DeleteRing:
                if (timerId.HasValue)
                {
                    _timers.Delete(timerId.Value);
                }
                break;
            case PendingAction.TapPill:
                Activate();
                _pill.TapForEdit();
                break;
        }
    }

    private void OnPointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _pressed = false;
        _dragging = false;
    }

    private static bool Contains(DependencyObject? source, DependencyObject ancestor)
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

    // ------------------------------------------------------------------ 拉伸

    private void OnStretchMoved(double dx, int minutes)
    {
        _stretchDx = dx;
        _stretchMinutes = minutes;
        _layoutDirty = true;
    }

    private void OnStretchTick()
    {
        if (_settings.PlayDragSound)
        {
            SoundService.Shared.PlayStretchTick();
        }
        if (_settings.HapticFeedback)
        {
            Haptics.Tick();
        }
    }

    private void OnStretchEnded(int minutes)
    {
        var timer = PillTimer;
        if (timer is not null)
        {
            _timers.UpdateDuration(timer.Id, minutes);
        }

        _stretchMinutes = null;
        var from = _stretchDx ?? 0;
        _stretchTween.Begin(from, 0, DMDesign.CollapseDuration,
            DMDesign.CollapseX1, DMDesign.CollapseY1, DMDesign.CollapseX2, DMDesign.CollapseY2, Now);
        if (_settings.PlayDragSound)
        {
            SoundService.Shared.Play(SoundKind.Pong);
        }
        if (_settings.HapticFeedback)
        {
            Haptics.Impact();
        }
        _pill.SetEditing(true);
        Activate();
        _pill.FocusTitle();
    }

    // ------------------------------------------------------------------ 悬停提示

    private void OnRingHoverChanged()
    {
        _hoveredRingId = _rings.Values.FirstOrDefault(ring => ring.Hovered)?.TimerId;
        UpdateTooltip();
    }

    private void UpdateTooltip()
    {
        if (_hoveredRingId is not Guid id)
        {
            _tooltip.Visibility = Visibility.Collapsed;
            return;
        }

        var timer = _timers.Rings.FirstOrDefault(t => t.Id == id);
        if (timer is null || !_rings.TryGetValue(id, out var ring))
        {
            _tooltip.Visibility = Visibility.Collapsed;
            return;
        }

        var title = timer.DisplayTitle;
        var time = TimerReminder.MmSs(timer.Remaining(_timers.Now));
        _tooltipTitle.Text = title;
        _tooltipTime.Text = time;
        _tooltipMeasure.Text = title + "  ·  " + time;
        _tooltipMeasure.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        var width = Math.Max(44,
            Math.Min(DMDesign.TooltipMaxWidth, Math.Ceiling(_tooltipMeasure.DesiredSize.Width) + 20));
        var height = DMDesign.TooltipHeight + DMDesign.TooltipTailHeight;
        var centerX = ring.CenterX(_root);
        centerX = Math.Clamp(centerX, width / 2 + 10, DMDesign.ContainerWidth - width / 2 - 10);

        var upper = IsWindowInUpperHalf();
        var ringCenterY = DMDesign.ContainerHeight / 2;
        var centerY = upper
            ? ringCenterY + DMDesign.CountdownRingSize / 2 + DMDesign.TooltipGap + height / 2
            : ringCenterY - DMDesign.CountdownRingSize / 2 - DMDesign.TooltipGap - height / 2;

        var left = centerX - width / 2;
        var top = centerY - height / 2;
        _tooltip.Width = width;
        _tooltip.Height = height;
        _tooltipContent.Margin = upper
            ? new Thickness(10, DMDesign.TooltipTailHeight, 10, 0)
            : new Thickness(10, 0, 10, DMDesign.TooltipTailHeight);
        _tooltipArrowUp = upper;
        _tooltipTailX = centerX - left;
        _tooltipGlass.ClipKey =
            $"{(upper ? 1 : 0)}|{_tooltipTailX:F1}|{width:F1}|{height:F1}";
        Canvas.SetLeft(_tooltip, left);
        Canvas.SetTop(_tooltip, top);
        _tooltip.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------------ 提示条

    private void UpdateMessage()
    {
        var message = _timers.LastMessage;
        if (message == _shownMessage)
        {
            return;
        }
        _shownMessage = message;

        if (string.IsNullOrEmpty(message))
        {
            _messageTimer?.Stop();
            _messageTimer = null;
            if (_message.Visibility == Visibility.Visible)
            {
                _messageTargetVisible = false;
                _messageTween.Begin(_messageOpacity, 0, 0.2, 0, 0, 0.58, 1, Now);
            }
            return;
        }

        _messageText.Text = message;
        _message.Visibility = Visibility.Visible;
        _message.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _message.DesiredSize;
        _message.CornerRadius = new CornerRadius(size.Height / 2);
        Canvas.SetLeft(_message, (DMDesign.ContainerWidth - size.Width) / 2);
        Canvas.SetTop(_message, DMDesign.ContainerHeight - 4 - size.Height);
        _messageTargetVisible = true;
        _messageTween.Begin(_messageOpacity, 1, 0.2, 0, 0, 0.58, 1, Now);

        _messageTimer?.Stop();
        _messageTimer = DispatcherQueue.CreateTimer();
        _messageTimer.Interval = TimeSpan.FromSeconds(2.6);
        _messageTimer.IsRepeating = false;
        _messageTimer.Tick += (_, _) =>
        {
            _messageTimer?.Stop();
            _messageTimer = null;
            _timers.ClearMessage();
        };
        _messageTimer.Start();
    }

    // ------------------------------------------------------------------ 右键菜单

    private void OnRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        var flyout = new MenuFlyout();
        var position = e.GetPosition(_root);

        var settings = new MenuFlyoutItem { Text = Loc.T("Settings") };
        settings.Click += (_, _) => SettingsRequested?.Invoke();
        flyout.Items.Add(settings);

        var history = new MenuFlyoutItem { Text = Loc.T("History") };
        history.Click += (_, _) => HistoryRequested?.Invoke();
        flyout.Items.Add(history);

        flyout.Items.Add(new MenuFlyoutItem
        {
            Text = Entitlements.Shared.IsPro
                ? Loc.T("PRO — unlimited reminders")
                : Loc.T("Free — %lld of %lld active",
                    _timers.ActiveCount,
                    Entitlements.Shared.ActiveLimit ?? Entitlements.Shared.FreeActiveLimit),
            IsEnabled = false,
        });
        flyout.Items.Add(new MenuFlyoutSeparator());

        var always = new ToggleMenuFlyoutItem
        {
            Text = Loc.T("Always on Desktop"),
            IsChecked = _settings.AlwaysOnDesktop,
        };
        always.Click += (_, _) => _settings.AlwaysOnDesktop = always.IsChecked;
        flyout.Items.Add(always);

        flyout.Items.Add(new MenuFlyoutSeparator());
        var quit = new MenuFlyoutItem { Text = Loc.T("Quit") };
        quit.Click += (_, _) => QuitRequested?.Invoke();
        flyout.Items.Add(quit);

        flyout.ShowAt(_root, new FlyoutShowOptions { Position = position });
        e.Handled = true;
    }

    // ------------------------------------------------------------------ 设置变更

    private void OnSettingsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppSettings.WidgetEffect):
                ApplyGlassAppearance();
                RestartCapture();
                break;
            case nameof(AppSettings.WidgetSize):
                ApplyRootScale();
                _layoutDirty = true;
                UpdateGlassPositions();
                ScheduleFrozenCapture();
                break;
            case nameof(AppSettings.DisplayFullText):
                SyncPillContent();
                _layoutDirty = true;
                break;
            case nameof(AppSettings.Language):
                SyncPillContent();
                SyncRings();
                _shownMessage = null;
                UpdateMessage();
                _layoutDirty = true;
                break;
            case nameof(AppSettings.WidgetPosition):
            case nameof(AppSettings.MonitorName):
                ApplyWindowPosition(force: false);
                break;
        }
    }

    private void OnLayoutChanged()
    {
        ApplyWindowPosition(force: false);
    }

    private void ApplyRootScale()
    {
        var scale = Math.Clamp(_settings.WidgetSize, 0.5, 1.5);
        _rootScale.ScaleX = scale;
        _rootScale.ScaleY = scale;
    }

    private void ApplyGlassAppearance()
    {
        var boost = _settings.WidgetEffect == WidgetEffect.FrozenBlur ? DMDesign.FrozenGlassTintBoost : 0;
        _pill.ApplyAppearance();
        _closeGlass.SetTintBoost(boost);
        _tooltipGlass.SetTintBoost(boost);
    }

    // ------------------------------------------------------------------ 截屏毛玻璃

    private void RestartCapture()
    {
        _frozenTimer?.Stop();
        _capture.Stop();
        if (_settings.WidgetEffect == WidgetEffect.LiquidGlass)
        {
            _capture.Start(90);
        }
        else
        {
            _capture.Snapshot();
        }
    }

    /// <summary>Frozen Blur 只在拖动 / 布局变化后补一帧，避免持续抓屏。</summary>
    private void ScheduleFrozenCapture()
    {
        if (_settings.WidgetEffect != WidgetEffect.FrozenBlur || !_loaded)
        {
            return;
        }
        _frozenTimer?.Stop();
        _frozenTimer = DispatcherQueue.CreateTimer();
        _frozenTimer.Interval = TimeSpan.FromMilliseconds(120);
        _frozenTimer.IsRepeating = false;
        _frozenTimer.Tick += (_, _) =>
        {
            _frozenTimer?.Stop();
            _frozenTimer = null;
            _capture.Snapshot();
        };
        _frozenTimer.Start();
    }

    private void OnCaptureUpdated()
    {
        UpdateGlassPositions();
    }

    private void UpdateGlassPositions()
    {
        var bitmap = _capture.Bitmap;
        if (bitmap is null)
        {
            return;
        }

        var pillScale = _rootScale.ScaleX * Math.Max(0.01, _pillScale.ScaleX);
        AttachSnapshot(_pill.Glass, bitmap, pillScale);
        AttachSnapshot(_pill.PreviewGlass, bitmap, pillScale);
        AttachSnapshot(_closeGlass, bitmap, _rootScale.ScaleX);
        AttachSnapshot(_tooltipGlass, bitmap, _rootScale.ScaleX);
    }

    private void AttachSnapshot(GlassSurface surface,
        Microsoft.UI.Xaml.Media.Imaging.WriteableBitmap bitmap, double scale)
    {
        if (surface.ActualWidth <= 0 || surface.ActualHeight <= 0)
        {
            return;
        }

        try
        {
            var transform = surface.TransformToVisual(RootHost);
            var origin = transform.TransformPoint(new Point(0, 0));
            surface.SetSnapshot(bitmap, DMDesign.ContainerWidth, DMDesign.ContainerHeight,
                origin.X, origin.Y, scale);
        }
        catch
        {
        }
    }

    // ------------------------------------------------------------------ 外观 / 原生

    private void ApplyWindowChrome()
    {
        try
        {
            // Win11 会给带 WS_DLGFRAME 的透明窗口描一圈白边；清掉该样式位即可。
            var style = GetWindowLongPtr(_hwnd, GwlStyle).ToInt64();
            var cleaned = style & ~(WsDlgFrame | WsBorder | WsThickFrame);
            if (cleaned != style)
            {
                SetWindowLongPtr(_hwnd, GwlStyle, (nint)cleaned);
                SetWindowPos(_hwnd, 0, 0, 0, 0, 0,
                    SwpNoMove | SwpNoSize | SwpNoZOrder | SwpFrameChanged);
            }

            var corner = DwmCornerDoNotRound;
            var cornerResult = DwmSetWindowAttribute(_hwnd, DwmWindowCornerPreference, ref corner, sizeof(int));
            var border = DwmColorNone;
            var borderResult = DwmSetWindowAttribute(_hwnd, DwmBorderColor, ref border, sizeof(int));
            App.Log($"chrome style={style:X}->{cleaned:X} corner={cornerResult} border={borderResult} hwnd={_hwnd}");
        }
        catch (Exception ex)
        {
            App.Log("chrome failed: " + ex.Message);
        }
    }

    private const int GwlStyle = -16;
    private const long WsDlgFrame = 0x00400000;
    private const long WsBorder = 0x00800000;
    private const long WsThickFrame = 0x00040000;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpFrameChanged = 0x0020;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern nint GetWindowLongPtr(nint hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);

    private static PathGeometry XGeometry(
        double x1, double y1, double x2, double y2,
        double x3, double y3, double x4, double y4)
    {
        var geometry = new PathGeometry();
        var first = new PathFigure { StartPoint = new Point(x1, y1) };
        first.Segments.Add(new LineSegment { Point = new Point(x2, y2) });
        geometry.Figures.Add(first);
        var second = new PathFigure { StartPoint = new Point(x3, y3) };
        second.Segments.Add(new LineSegment { Point = new Point(x4, y4) });
        geometry.Figures.Add(second);
        return geometry;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hwnd, int cmd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint hwnd, int attribute, ref int value, int size);
}
