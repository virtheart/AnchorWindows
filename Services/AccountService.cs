using System;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace AnchorWindows.Services;

public sealed class AccountUser
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string Nickname { get; set; } = string.Empty;
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string Role { get; set; } = "user";
}

public sealed class ApiException : Exception
{
    public int Status { get; }
    /// <summary>错误响应体：403 QUOTA_EXCEEDED 里会带最新 quota</summary>
    public string Body { get; }
    public ApiException(int status, string message, string body = "") : base(message)
    {
        Status = status;
        Body = body;
    }
}

/// <summary>
/// 账号密码登录 + 注册邮箱验证码。登录态 = 后端签发的会话 token，存在 %LocalAppData%\AnchorWindows\account.json。
/// 会话有效期由服务端统一按「最后一次活动起 7 天」滑动续期，Mac / Windows / Web 三端一致，客户端无需刷新 token。
/// </summary>
public sealed class AccountService
{
    public static AccountService Shared { get; } = new();

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>开发环境（Debug）用局域网开发机，生产环境（Release）用正式域名。</summary>
#if DEBUG
    public const string DefaultServer = "http://192.168.31.44:3000";
#else
    public const string DefaultServer = "https://anchor.virtheart.com";
#endif

    private sealed class Persisted
    {
        public string ServerUrl { get; set; } = DefaultServer;
        public string? Token { get; set; }
        public AccountUser? User { get; set; }
        public string ClientId { get; set; } = string.Empty;
    }

    private readonly string _path;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private Persisted _data = new();

    public event Action? Changed;

    /// <summary>服务器地址固定，不提供用户修改。</summary>
    public string ServerUrl => DefaultServer;
    public string? Token => _data.Token;
    public AccountUser? User => _data.User;
    public string ClientId => _data.ClientId;
    public bool IsSignedIn => !string.IsNullOrEmpty(_data.Token) && _data.User is not null;

    private AccountService()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnchorWindows");
        Directory.CreateDirectory(dir);
        _path = Path.Combine(dir, "account.json");
        try
        {
            if (File.Exists(_path))
            {
                _data = JsonSerializer.Deserialize<Persisted>(File.ReadAllText(_path), Json) ?? new Persisted();
            }
        }
        catch
        {
            _data = new Persisted();
        }
        if (string.IsNullOrEmpty(_data.ClientId))
        {
            _data.ClientId = "win-" + Guid.NewGuid().ToString();
            Save();
        }
    }

    private void Save()
    {
        try { File.WriteAllText(_path, JsonSerializer.Serialize(_data, Json)); } catch { }
    }

    public Uri? BaseUri => Uri.TryCreate(ServerUrl.TrimEnd('/') + "/", UriKind.Absolute, out var u) ? u : null;

    /// <summary>带鉴权的 JSON 请求；非 2xx 抛 ApiException。</summary>
    public async Task<string> RequestAsync(HttpMethod method, string path, object? body = null)
    {
        var baseUri = BaseUri ?? throw new ApiException(0, "Invalid server address");
        using var req = new HttpRequestMessage(method, new Uri(baseUri, path.TrimStart('/')));
        req.Headers.Add("X-Client-Id", ClientId);
        if (!string.IsNullOrEmpty(Token))
        {
            req.Headers.Add("Authorization", "Bearer " + Token);
        }
        if (body is not null)
        {
            req.Content = new StringContent(JsonSerializer.Serialize(body, Json), Encoding.UTF8, "application/json");
        }
        using var resp = await _http.SendAsync(req);
        var text = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode)
        {
            string? msg = null;
            try { msg = JsonDocument.Parse(text).RootElement.GetProperty("error").GetString(); } catch { }
            if ((int)resp.StatusCode == 401 && IsSignedIn && path != "/api/auth/login")
            {
                ClearSession();
            }
            throw new ApiException((int)resp.StatusCode, msg ?? $"HTTP {(int)resp.StatusCode}", text);
        }
        return text;
    }

    /// <summary>注册前发送邮箱验证码。成功返回 null，失败返回错误文案。三端共用 POST /api/auth/email-code。</summary>
    public async Task<string?> SendEmailCodeAsync(string email)
    {
        var addr = email.Trim().ToLowerInvariant();
        if (addr.Length == 0 || !addr.Contains('@') || !addr.Contains('.'))
        {
            return Loc.T("Please enter a valid email address");
        }
        try
        {
            await RequestAsync(HttpMethod.Post, "/api/auth/email-code", new { email = addr });
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>登录 / 注册；注册必须带邮箱与已收到的验证码。成功返回 null，失败返回错误文案。</summary>
    public async Task<string?> SignInAsync(string username, string password, bool register, string? email = null, string? code = null)
    {
        username = username.Trim();
        if (username.Length == 0 || password.Length == 0)
        {
            return Loc.T("Please enter username and password");
        }
        if (register && password.Length < 8)
        {
            return Loc.T("Password must be at least 8 characters");
        }

        string addr = string.Empty;
        string c = string.Empty;
        if (register)
        {
            addr = (email ?? string.Empty).Trim().ToLowerInvariant();
            if (addr.Length == 0 || !addr.Contains('@') || !addr.Contains('.'))
            {
                return Loc.T("Please enter a valid email address");
            }
            c = (code ?? string.Empty).Trim();
            var digitsOnly = c.Length == 6;
            if (digitsOnly)
            {
                foreach (var ch in c)
                {
                    if (ch < '0' || ch > '9') { digitsOnly = false; break; }
                }
            }
            if (!digitsOnly)
            {
                return Loc.T("Please enter the 6-digit email code");
            }
        }

        try
        {
            var text = await RequestAsync(HttpMethod.Post, register ? "/api/auth/register" : "/api/auth/login", new
            {
                username,
                password,
                platform = "windows",
                deviceName = Environment.MachineName,
                email = register ? addr : null,
                code = register ? c : null,
            });
            using var doc = JsonDocument.Parse(text);
            _data.Token = doc.RootElement.GetProperty("token").GetString();
            _data.User = JsonSerializer.Deserialize<AccountUser>(doc.RootElement.GetProperty("user").GetRawText(), Json);
            Save();
            // 登录 / 注册响应直接带回套餐与今日额度，登录后无需再请求一次 /me
            Entitlements.Shared.ApplyFromResponse(text);
            Changed?.Invoke();
            SyncService.Shared.Start();
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>绑定 / 修改 / 清空手机号（只做唯一约束，不做短信验证）。成功返回 null。</summary>
    public async Task<string?> UpdatePhoneAsync(string phone)
    {
        try
        {
            var text = await RequestAsync(new HttpMethod("PATCH"), "/api/auth/me", new { phone });
            using var doc = JsonDocument.Parse(text);
            _data.User = JsonSerializer.Deserialize<AccountUser>(doc.RootElement.GetProperty("user").GetRawText(), Json);
            Save();
            Changed?.Invoke();
            return null;
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    public async Task SignOutAsync()
    {
        try { await RequestAsync(HttpMethod.Post, "/api/auth/logout"); } catch { }
        ClearSession();
    }

    /// <summary>本地清掉登录态并停止同步（本地数据保留）。</summary>
    public void ClearSession()
    {
        _data.Token = null;
        _data.User = null;
        Save();
        SyncService.Shared.Stop();
        Entitlements.Shared.Clear();
        Changed?.Invoke();
    }
}
