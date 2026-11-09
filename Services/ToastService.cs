using System;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace AnchorWindows.Services;

/// <summary>
/// 系统通知（对标 Mac NotificationService）。Mac 用 UNUserNotificationCenter 在创建时
/// 预约到点通知；Windows 这边是常驻托盘应用，倒计时由 TimerManager 自己走，
/// 到点直接推一条 toast，不再预排系统计划通知。
/// </summary>
public static class ToastService
{
    private static bool _ready;
    private static ToastNotifier? _notifier;

    /// <summary>点 toast 时唤出浮窗（对标 Mac 点通知切回应用）。</summary>
    public static event Action? Activated;

    public static void Initialize()
    {
        try
        {
            _notifier = ToastNotificationManager.CreateToastNotifier();
            _ready = true;
        }
        catch
        {
            _ready = false;
        }
    }

    public static void Fire(string title, string body, bool sound)
    {
        if (!_ready || _notifier is null)
        {
            return;
        }

        try
        {
            var xml = new XmlDocument();
            var audio = sound ? string.Empty : "<audio silent=\"true\" />";
            xml.LoadXml(
                "<toast activationType=\"foreground\">" +
                "<visual><binding template=\"ToastGeneric\">" +
                $"<text>{Escape(title)}</text><text>{Escape(body)}</text>" +
                "</binding></visual>" +
                audio +
                "</toast>");

            var toast = new ToastNotification(xml);
            toast.Activated += (_, _) => Activated?.Invoke();
            _notifier.Show(toast);
        }
        catch
        {
        }
    }

    private static string Escape(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
}
