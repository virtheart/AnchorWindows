using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AnchorWindows.Controls;

/// <summary>尚未接入功能的页签占位：一个图标 + 一句说明。</summary>
public sealed partial class EmptyState : UserControl
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(EmptyState),
        new PropertyMetadata(string.Empty, (d, e) => ((EmptyState)d).GlyphIcon.Glyph = (string)e.NewValue));

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(EmptyState),
        new PropertyMetadata(string.Empty, (d, e) => ((EmptyState)d).TitleText.Text = (string)e.NewValue));

    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(
        nameof(Message), typeof(string), typeof(EmptyState),
        new PropertyMetadata(string.Empty, (d, e) => ((EmptyState)d).MessageText.Text = (string)e.NewValue));

    public EmptyState()
    {
        InitializeComponent();
    }

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Message
    {
        get => (string)GetValue(MessageProperty);
        set => SetValue(MessageProperty, value);
    }
}
