using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using AnchorWindows.Settings;

namespace AnchorWindows.Services;

/// <summary>服务端 quota 契约（/api/auth/me、登录响应、/api/timers 共用）。</summary>
public sealed class EntitlementQuota
{
    public string Plan { get; set; } = "free";
    public bool IsPro { get; set; }
    public int? DailyLimit { get; set; } = 5;
    public int UsedToday { get; set; }
    public int? Remaining { get; set; } = 5;
    /// <summary>下一个自然日零点（毫秒，北京时间日界）</summary>
    public long ResetAt { get; set; }
}

/// <summary>
/// 账号权益：PRO 状态 + 每日创建额度。服务端按账号统计当日新建数量，是唯一真相；
/// 这里只缓存与「提交草稿时本地预扣」，联网响应一到即被校准，离线也不会连点破限。
/// </summary>
public sealed class Entitlements
{
    public static Entitlements Shared { get; } = new();
    public const int FreeDailyLimit = 5;

    private readonly string _path;
    // 独立配置：必须把 null（PRO 不限量）也写进缓存，不能复用 AccountService.Json 的 WhenWritingNull
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private EntitlementQuota? _quota;

    public event Action? Changed;
    /// <summary>未登录却想创建：打开设置窗口的账号页</summary>
    public static event Action? RequireSignIn;
    /// <summary>免费额度用尽：打开设置窗口的套餐页</summary>
    public static event Action? RequireUpgrade;

    private Entitlements()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnchorWindows");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "entitlements.json");
        Restore();
    }

    public bool IsPro => _quota?.IsPro ?? false;
    public int UsedToday => _quota?.UsedToday ?? 0;
    public int? Remaining => _quota?.Remaining ?? FreeDailyLimit;
    public int DailyLimit => _quota?.DailyLimit ?? FreeDailyLimit;
    public bool IsSignedIn => AccountService.Shared.IsSignedIn;
    public bool CanCreate => IsSignedIn && (IsPro || (Remaining ?? 0) > 0);

    /// <summary>启动时先装缓存，再异步向服务端核对。</summary>
    public void Bootstrap()
    {
        Restore();
        _ = RefreshAsync();
    }

    public void Apply(EntitlementQuota q)
    {
        // 跨过日界但还没联网：本地先按新一天放行，联网后由服务端纠正
        if (DateTimeOffset.FromUnixTimeMilliseconds(q.ResetAt).UtcDateTime <= DateTime.UtcNow)
        {
            q.UsedToday = 0;
            q.Remaining = q.DailyLimit ?? FreeDailyLimit;
        }
        _quota = q;
        try { File.WriteAllText(_path, JsonSerializer.Serialize(q, _json)); } catch { }
        // AppSettings.IsPro 只是旧 UI 的镜像，不再提供任何本地解锁入口
        if (AppSettings.Shared.IsPro != q.IsPro) AppSettings.Shared.IsPro = q.IsPro;
        Changed?.Invoke();
    }

    private void Restore()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var q = JsonSerializer.Deserialize<EntitlementQuota>(File.ReadAllText(_path), _json);
            if (q is not null) Apply(q);
        }
        catch { }
    }

    /// <summary>草稿提交后本地先扣一次；服务端下次响应会校准。</summary>
    public void ConsumeLocal()
    {
        if (IsPro || _quota is null) return;
        Apply(new EntitlementQuota
        {
            Plan = _quota.Plan,
            IsPro = _quota.IsPro,
            DailyLimit = _quota.DailyLimit,
            UsedToday = _quota.UsedToday + 1,
            Remaining = Math.Max(0, (_quota.Remaining ?? FreeDailyLimit) - 1),
            ResetAt = _quota.ResetAt,
        });
    }

    public void Clear()
    {
        _quota = null;
        try { File.Delete(_path); } catch { }
        if (AppSettings.Shared.IsPro) AppSettings.Shared.IsPro = false;
        Changed?.Invoke();
    }

    public async Task RefreshAsync()
    {
        if (!AccountService.Shared.IsSignedIn) return;
        try
        {
            var text = await AccountService.Shared.RequestAsync(HttpMethod.Get, "/api/auth/me");
            ApplyFromResponse(text);
        }
        catch { /* 离线：沿用本地缓存 */ }
    }

    /// <summary>从任意带 quota 的响应体里抽取并应用（登录、/api/timers、403 都一样）。</summary>
    public void ApplyFromResponse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("quota", out var node)) return;
            var q = JsonSerializer.Deserialize<EntitlementQuota>(node.GetRawText(), _json);
            if (q is not null) Apply(q);
        }
        catch { }
    }

    public static void RaiseRequireSignIn() => RequireSignIn?.Invoke();
    public static void RaiseRequireUpgrade() => RequireUpgrade?.Invoke();
}
