using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AnchorWindows.Model;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace AnchorWindows.Services;

/// <summary>
/// 升级引导：与 Mac 的 ProPaywallView 流程一致（额度用尽自动弹出、四档套餐、支付宝支付、
/// 支付后自动刷新权益），外观用 WinUI 原生 ContentDialog，不照搬 macOS sheet。
/// </summary>
public static class UpgradeDialog
{
    public static async Task ShowAsync(XamlRoot root)
    {
        var plans = await Billing.LoadPlansAsync();
        var panel = new StackPanel { Spacing = 8 };
        var radios = new List<RadioButton>();

        foreach (var p in plans)
        {
            var rb = new RadioButton
            {
                GroupName = "anchor-plan",
                Tag = p.Key,
                IsChecked = p.Key == "lifetime",
                Content = $"{p.Title}   ¥{Price(p.PriceCents)}  {Period(p.Period)}",
            };
            radios.Add(rb);
            panel.Children.Add(rb);
        }
        if (plans.Count == 0)
        {
            panel.Children.Add(new TextBlock
            {
                Text = Loc.T("Plans are unavailable right now. Please try again later."),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.T("Anchor PRO"),
            Content = panel,
            PrimaryButtonText = Loc.T("Pay with Alipay"),
            CloseButtonText = Loc.T("Not now"),
            DefaultButton = ContentDialogButton.Primary,
            IsPrimaryButtonEnabled = plans.Count > 0,
        };

        var result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;

        var key = radios.FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? "lifetime";
        var (payUrl, orderId, error) = await Billing.CreateOrderAsync(key);
        if (payUrl is null || orderId is null)
        {
            TimerManager.Shared.PostMessage(error ?? Loc.T("Could not create order"));
            return;
        }

        await Launcher.LaunchUriAsync(new Uri(payUrl));
        TimerManager.Shared.PostMessage(Loc.T("Complete the payment in your browser. The app will update automatically."));
        _ = Billing.WaitForPaidAsync(orderId);
    }

    private static string Price(int cents)
    {
        var value = cents / 100.0;
        return value == Math.Round(value) ? ((int)value).ToString() : value.ToString("0.00");
    }

    private static string Period(string period) => period switch
    {
        "month" => Loc.T("/ month"),
        "year" => Loc.T("/ year"),
        _ => Loc.T("one-time"),
    };
}
