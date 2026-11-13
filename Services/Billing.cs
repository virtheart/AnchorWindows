using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using AnchorWindows.Model;

namespace AnchorWindows.Services;

public sealed class BillingPlan
{
    public string Key { get; set; } = "";
    public int PriceCents { get; set; }
    public string Title { get; set; } = "";
    public string Period { get; set; } = "";
    public string Plan { get; set; } = "";
}

/// <summary>支付宝电脑网站支付：下单、打开浏览器、轮询订单。价格与权益全部以服务端为准。</summary>
public static class Billing
{
    public static async Task<List<BillingPlan>> LoadPlansAsync()
    {
        try
        {
            var text = await AccountService.Shared.RequestAsync(HttpMethod.Get, "/api/billing/plans");
            using var doc = JsonDocument.Parse(text);
            return JsonSerializer.Deserialize<List<BillingPlan>>(
                       doc.RootElement.GetProperty("plans").GetRawText(), AccountService.Json)
                   ?? new List<BillingPlan>();
        }
        catch
        {
            return new List<BillingPlan>();
        }
    }

    public static async Task<(string? payUrl, string? orderId, string? error)> CreateOrderAsync(string planKey)
    {
        try
        {
            var text = await AccountService.Shared.RequestAsync(HttpMethod.Post, "/api/billing/orders", new { plan = planKey });
            using var doc = JsonDocument.Parse(text);
            return (
                doc.RootElement.GetProperty("payUrl").GetString(),
                doc.RootElement.GetProperty("order").GetProperty("id").GetString(),
                null);
        }
        catch (Exception ex)
        {
            return (null, null, ex.Message);
        }
    }

    /// <summary>后台轮询订单；异步通知到不了时服务端会主动查单兜底。</summary>
    public static async Task WaitForPaidAsync(string orderId, int attempts = 40)
    {
        for (var i = 0; i < attempts; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(3));
            try
            {
                var text = await AccountService.Shared.RequestAsync(HttpMethod.Get, "/api/billing/orders/" + orderId);
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.GetProperty("order").GetProperty("status").GetString() == "paid")
                {
                    await Entitlements.Shared.RefreshAsync();
                    TimerManager.Shared.PostMessage(Loc.T("PRO activated. Thank you!"));
                    return;
                }
            }
            catch { }
        }
        TimerManager.Shared.PostMessage(Loc.T("Payment not confirmed yet. Please try Sync in a moment."));
    }
}
