using System;

namespace AnchorWindows.Controls;

/// <summary>
/// Widget 窗口级手势协调：控件在 PointerPressed 里置 <see cref="SuppressDrag"/>，
/// 告诉窗口「这一下属于控件自己（拉伸 / 输入 / 图标点击），别把它当成拖动窗口」。
/// 窗口在 PointerReleased 统一复位。
/// </summary>
public static class WidgetInteraction
{
    public static bool SuppressDrag { get; set; }
}
