using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using AnchorWindows.Settings;

namespace AnchorWindows.Services;

public sealed class EntitlementFeatures
{
    public bool UnlimitedActive { get; set; }
    public bool History { get; set; }
    public bool CloudSync { get; set; }
}

public sealed class EntitlementLimits
{
    /// <summary>null = 不限量</summary>
    public int? ActiveTimers { get; set; }
}

/// <summary>服务端下发的权益契约（/api/auth/me、登录、/api/timers 共用）。</summary>
public sealed class AppEntitlements
{
    public string Tier { get; set; } = "free";
    public bool IsPro { get; set; }
    public EntitlementFeatures Features { get; set; } = new();
    public EntitlementLimits Limits { get; set; } = new();
    public int ActiveCount { get; set; }
    public int FreeActiveLimit { get; set; } = 3;
}

/// <summary>
/// 账号权益：会员档位、活跃提醒上限、历史记录权限全部由服务端决定。
/// 客户端只缓存与即时判断，真正的拦截在服务端 POST /api/timers。
/// </summary>
public sealed class Entitlements
{
    public static Entitlements Shared { get; } = new();

    private readonly string _path;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);
    private AppEntitlements? _data;

    public event Action? Changed;
    public static event Action? RequireSignIn;
    public static event Action? RequireUpgrade;

    private Entitlements()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnchorWindows");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "entitlements.json");
        Restore();
    }

    public string Tier => _data?.Tier ?? "free";
    public bool IsPro => _data?.IsPro ?? false;
    public bool UnlimitedActive => _data?.Features?.UnlimitedActive ?? false;
    public bool HistoryUnlocked => _data?.Features?.History ?? false;
    public int? ActiveLimit => _data?.Limits?.ActiveTimers ?? 3;
    public int ServerActiveCount => _data?.ActiveCount ?? 0;
    public int FreeActiveLimit => _data?.FreeActiveLimit ?? 3;
    public bool IsSignedIn => AccountService.Shared.IsSignedIn;

    /// <summary>本地实时活跃数（已提交、未完成）与服务端口径一致。</summary>
    public bool CanCreate(int localActive)
    {
        if (!IsSignedIn) return false;
        if (UnlimitedActive) return true;
        var limit = ActiveLimit;
        return limit is null || localActive < limit.Value;
    }

    public void Bootstrap()
    {
        Restore();
        _ = RefreshAsync();
    }

    public void Apply(AppEntitlements e)
    {
        _data = e;
        try { File.WriteAllText(_path, JsonSerializer.Serialize(e, _json)); } catch { }
        // AppSettings.IsPro 只是旧 UI 的镜像，不再提供任何本地解锁入口
        if (AppSettings.Shared.IsPro != e.IsPro) AppSettings.Shared.IsPro = e.IsPro;
        Changed?.Invoke();
    }

    private void Restore()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var e = JsonSerializer.Deserialize<AppEntitlements>(File.ReadAllText(_path), _json);
            if (e is not null) Apply(e);
        }
        catch { }
    }

    public void Clear()
    {
        _data = null;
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

    public void ApplyFromResponse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("entitlements", out var node)) return;
            var e = JsonSerializer.Deserialize<AppEntitlements>(node.GetRawText(), _json);
            if (e is not null) Apply(e);
        }
        catch { }
    }

    public static void RaiseRequireSignIn() => RequireSignIn?.Invoke();
    public static void RaiseRequireUpgrade() => RequireUpgrade?.Invoke();
}
