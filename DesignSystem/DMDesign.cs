using Windows.UI;

namespace AnchorWindows.DesignSystem;

/// <summary>
/// DeskMinder 2.1.1 实测设计规格（与 Mac 端 DMDesign.swift 一一对应，单位 = DIP）。
/// </summary>
internal static class DMDesign
{
    // 悬浮按钮（收起态）
    public const double WidgetWidth = 42;
    public const double WidgetHeight = 36;
    public const double WidgetCornerRadius = 16;
    public static readonly Color WidgetFill = Color.FromArgb(255, 12, 12, 12);
    public const double PlusSize = 15;
    public static readonly Color ShadowColor = Color.FromArgb(77, 0, 0, 0);
    public const double ShadowRadius = 6;
    public const double ShadowY = 2;

    // 容器窗口
    public const double ContainerWidth = 800;
    public const double ContainerHeight = 106;
    public const double LaunchTopGap = 49;
    public const double DragTopGap = 34;

    // 运行态 / 编辑态
    public const double CloseWidth = 40;
    public const double CloseHeight = 34;
    public const double CloseCornerRadius = 13;
    public const double PillHeight = 36;
    public const double PillWidthRunning = 140;
    public const double PillWidthEditing = 198;
    public const double PillWidthFullText = 190;
    public const double ElementGap = 11.5;
    public static readonly Color PillStroke = Color.FromArgb(41, 255, 255, 255);
    public const double RingDiameter = 24;

    // NSVisualEffectView(.hudWindow) 明暗/彩色底实测的材质响应，随后再叠同一层 tint。
    public const double GlassBackdropSaturation = 1.9;
    public const double GlassBackdropGain = 0.48;
    public const double GlassBackdropOffset = 0.46;
    public const double GlassBlurRadius = 18;
    public const double GlassTintAlpha = 0.39;
    public const double GlassOverlayAlpha = 0.0;
    public const double FrozenGlassTintBoost = 0.07;
    public static readonly Color GlassShadow = Color.FromArgb(140, 0, 0, 0);
    public const double GlassShadowRadius = 18;
    public const double GlassShadowY = 6;

    public const double ClockSize = 17;
    public const double ClockLineWidth = 1;
    public const double ClockHandWidth = 2;
    public const double HandleBarWidth = 2.5;
    public const double HandleBarHeight = 11;
    public const double HandleBarSpacing = 3;
    public const double HandleBarOpacity = 0.65;
    public const double HandleTrailingInset = 5.25;
    public const double MinuteTextSize = 11.5;

    // 拉伸 / RubberShape
    public const double StretchPointsPerMinute = 6.8;
    public const int StretchMinMinutes = 1;
    public const int StretchMaxMinutes = 99;
    public const double StretchWidthFactor = 0.48;
    public const double StretchPinchDivisor = 1100;
    public const double StretchMaxPinch = 0.31;
    public const double StretchSubtitleMinWidth = 190;

    // 关闭 / 提交 / 进度圆环
    public const double CloseTravel = 71;
    public const double TimeBlockHeight = 30;
    public const double TimeBlockCornerRadius = 15;
    public const double SweepBandRatio = 0.62;
    public const double SweepDuration = 0.40;
    public const double CountdownRingSize = 34;
    public const double CountdownRingLineWidth = 3;
    public const double RingArcLift = 3.2;

    public static readonly Color Accent = Color.FromArgb(255, 77, 184, 102);

    // 悬停提示 / 手动输入时间
    public const double TooltipHeight = 22;
    public const double TooltipRadius = 7;
    public const double TooltipTailWidth = 11;
    public const double TooltipTailHeight = 4;
    public const double TooltipGap = 4;
    public const double TooltipFontSize = 11;
    public const double TooltipMaxWidth = 190;

    public const int MaxManualMinutes = 999;
    public const double TimePreviewWidth = 46;
    public const double TimePreviewHeight = 22;
    public const double TimePreviewRadius = 5;
    public const double TimePreviewGap = 4;
    public const double TimePreviewOffsetX = 24;
    public const double TimeFieldWidth = 34;

    // 设置窗口
    public const double SettingsWidth = 740;
    public const double SettingsHeight = 648;
    public const double SettingsSidebarWidth = 231.5;
    public const double SettingsCardRadius = 10;

    // 全屏提醒纵向 alpha 蒙版：(alpha, location)，location 0 = 屏幕底部、1 = 顶部
    public static readonly (double Alpha, double Location)[] ReminderFadeStops =
    {
        (0.92, 0.00), (0.85, 0.12), (0.70, 0.20), (0.50, 0.25), (0.36, 0.30),
        (0.30, 0.35), (0.255, 0.40), (0.215, 0.45), (0.18, 0.50), (0.145, 0.55),
        (0.10, 0.60), (0.05, 0.65), (0.00, 0.70), (0.00, 1.00),
    };
    public const double ReminderDimBottom = 0.22;
    public const double ReminderDimBlur = 60;

    // 动效（逐帧曲线）
    public const double ExpandX1 = 0.34, ExpandY1 = 1.62, ExpandX2 = 0.64, ExpandY2 = 1, ExpandDuration = 0.40;
    public const double CollapseX1 = 0.34, CollapseY1 = 1.56, CollapseX2 = 0.64, CollapseY2 = 1, CollapseDuration = 0.34;
    public const double CloseX1 = 0.25, CloseY1 = 1.15, CloseX2 = 0.35, CloseY2 = 1, CloseDuration = 0.52;
    public const double ArcX1 = 0.30, ArcY1 = 0.12, ArcX2 = 0.55, ArcY2 = 1, ArcDuration = 0.28;
    public const double PressScale = 0.93;

    public const int FreeTimerLimit = 5;
}
