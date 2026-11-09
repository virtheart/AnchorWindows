using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AnchorWindows.Controls;

/// <summary>
/// 设置页的单行卡片：左侧标题 + 说明，右侧放开关 / 下拉。
/// 用依赖属性而不是 x:Bind，父级 XAML 在构造之后赋值时能立刻拿到。
/// </summary>
public sealed partial class SettingsCard : UserControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(
        nameof(Title), typeof(string), typeof(SettingsCard),
        new PropertyMetadata(string.Empty, (d, e) => ((SettingsCard)d).TitleText.Text = (string)e.NewValue));

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(string), typeof(SettingsCard),
        new PropertyMetadata(string.Empty, (d, e) => ((SettingsCard)d).SetDescription((string)e.NewValue)));

    public static readonly DependencyProperty ActionContentProperty = DependencyProperty.Register(
        nameof(ActionContent), typeof(object), typeof(SettingsCard),
        new PropertyMetadata(null, (d, e) => ((SettingsCard)d).ActionPresenter.Content = e.NewValue));

    public SettingsCard()
    {
        InitializeComponent();
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public object? ActionContent
    {
        get => GetValue(ActionContentProperty);
        set => SetValue(ActionContentProperty, value);
    }

    private void SetDescription(string text)
    {
        DescriptionText.Text = text;
        DescriptionText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }
}
