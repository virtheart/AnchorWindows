using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace AnchorWindows.Services;

/// <summary>
/// 升级引导：与 Mac 的 ProPaywallView 流程一致（额度用尽自动弹出、主按钮去官网开通），
/// 但用 WinUI 原生 ContentDialog 承载，外观遵循 Windows 风格，不照搬 macOS sheet。
/// 套餐与额度本身完全由服务端判定，这里只负责引导。
/// </summary>
public static class UpgradeDialog
{
    public static async Task ShowAsync(XamlRoot root)
    {
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.T("Anchor PRO"),
            Content = Loc.T("You've used all 5 free creations for today. PRO removes the daily limit and is tied to your Anchor account."),
            PrimaryButtonText = Loc.T("Continue on the Web"),
            CloseButtonText = Loc.T("Not now"),
            DefaultButton = ContentDialogButton.Primary,
        };
        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;
        // 与 Mac 的 AppLinks.website 保持同一落地页（官网首页）
        var baseUri = AccountService.Shared.BaseUri;
        if (baseUri is not null)
        {
            await Launcher.LaunchUriAsync(baseUri);
        }
    }
}
