using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AnchorWindows.Model;
using Microsoft.UI.Dispatching;

namespace AnchorWindows.Services;

/// <summary>线上格式：时间戳均为毫秒，状态 / 模式为字符串（与 Mac、网页端一致）。</summary>
public sealed class WireTimer
{
    public string Id { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public double Duration { get; set; }
    public long CreatedAt { get; set; }
    public long FireDate { get; set; }
    public string Mode { get; set; } = "Reminder";
    public string State { get; set; } = "running";
    public double? PausedRemaining { get; set; }
    public long? CompletedAt { get; set; }
    public long? UpdatedAt { get; set; }
    public bool? Deleted { get; set; }

    public bool SameContent(WireTimer o) =>
        Id == o.Id && Title == o.Title && Duration == o.Duration && CreatedAt == o.CreatedAt
        && FireDate == o.FireDate && Mode == o.Mode && State == o.State
        && PausedRemaining == o.PausedRemaining && CompletedAt == o.CompletedAt;
}

/// <summary>
/// 与后端同步计时器（提醒 / 任务）：REST 拉取合并 + 差异推送，WebSocket（/ws）接收其他设备的实时变更。
/// 所有逻辑跑在 UI 线程（await 会回到 UI 同步上下文），因此可直接操作 TimerManager。
/// 对标 Mac SyncService；冲突策略：连上时服务端为准，之后 last-write-wins。
/// </summary>
public sealed class SyncService
{
    public static SyncService Shared { get; } = new();

    public enum SyncStatus { Offline, Connecting, Connected }

    public SyncStatus Status { get; private set; } = SyncStatus.Offline;
    public DateTime? LastSyncAt { get; private set; }
    public event Action? StatusChanged;

    private readonly AccountService _account = AccountService.Shared;
    private DispatcherQueue? _dispatcher;
    private DispatcherQueueTimer? _debounce;
    private CancellationTokenSource? _cts;
    private bool _running;
    private bool _initialSyncDone;
    private readonly Dictionary<string, WireTimer> _lastSent = new();

    private SyncService() { }

    /// <summary>应用启动时调用一次，记下 UI 调度器；已登录则立即开始同步。</summary>
    public void Attach(DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        Start();
    }

    public void Start()
    {
        if (_running || !_account.IsSignedIn || _dispatcher is null)
        {
            return;
        }
        _running = true;
        _cts = new CancellationTokenSource();
        _ = RunAsync(_cts.Token);
    }

    public void Stop()
    {
        _running = false;
        _initialSyncDone = false;
        _cts?.Cancel();
        _cts = null;
        _lastSent.Clear();
        SetStatus(SyncStatus.Offline);
    }

    public async void SyncNow()
    {
        if (!_running)
        {
            Start();
            return;
        }
        await PullAndMergeAsync();
    }

    private void SetStatus(SyncStatus s)
    {
        Status = s;
        StatusChanged?.Invoke();
    }

    // MARK: - WebSocket 循环（断线指数退避重连）

    private async Task RunAsync(CancellationToken ct)
    {
        var backoff = 2;
        while (!ct.IsCancellationRequested && _account.IsSignedIn)
        {
            try
            {
                await ConnectOnceAsync(ct);
                backoff = 2;
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                App.Log("sync ws: " + ex.Message);
            }
            _initialSyncDone = false;
            SetStatus(SyncStatus.Offline);
            try { await Task.Delay(TimeSpan.FromSeconds(backoff), ct); } catch { return; }
            backoff = Math.Min(backoff * 2, 30);
            // token 可能已被吊销：验证一下，401 时 RequestAsync 内部会 ClearSession 并终止循环
            // 顺带刷新套餐与今日额度
            try { Entitlements.Shared.ApplyFromResponse(await _account.RequestAsync(HttpMethod.Get, "/api/auth/me")); } catch { }
        }
    }

    private async Task ConnectOnceAsync(CancellationToken ct)
    {
        var baseUri = _account.BaseUri ?? throw new InvalidOperationException("bad server url");
        var ub = new UriBuilder(baseUri)
        {
            Scheme = baseUri.Scheme == "https" ? "wss" : "ws",
            Path = "/ws",
            Query = $"token={Uri.EscapeDataString(_account.Token ?? "")}&clientId={Uri.EscapeDataString(_account.ClientId)}",
        };
        using var ws = new ClientWebSocket();
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(25);
        SetStatus(SyncStatus.Connecting);
        await ws.ConnectAsync(ub.Uri, ct);
        SetStatus(SyncStatus.Connected);
        await PullAndMergeAsync();

        var buffer = new byte[16 * 1024];
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            using var ms = new System.IO.MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await ws.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    return;
                }
                ms.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);
            Handle(Encoding.UTF8.GetString(ms.ToArray()));
        }
    }

    private void Handle(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            switch (root.GetProperty("type").GetString())
            {
                case "timer.upsert":
                    var w = JsonSerializer.Deserialize<WireTimer>(root.GetProperty("timer").GetRawText(), AccountService.Json);
                    if (w is not null)
                    {
                        ApplyRemote(w, initial: false);
                    }
                    break;
                case "timer.delete":
                    var id = root.GetProperty("id").GetString();
                    if (id is not null && Guid.TryParse(id, out var guid))
                    {
                        _lastSent.Remove(id);
                        TimerManager.Shared.ApplyRemoteDelete(guid);
                    }
                    break;
                case "announcement":
                    TimerManager.Shared.PostMessage(Loc.T("Announcement: %@", root.GetProperty("message").GetString() ?? ""));
                    break;
            }
        }
        catch (Exception ex)
        {
            App.Log("sync handle: " + ex.Message);
        }
    }

    // MARK: - 拉取 & 合并

    private async Task PullAndMergeAsync()
    {
        try
        {
            var text = await _account.RequestAsync(HttpMethod.Get, "/api/timers");
            using var doc = JsonDocument.Parse(text);
            var list = JsonSerializer.Deserialize<List<WireTimer>>(doc.RootElement.GetProperty("timers").GetRawText(), AccountService.Json)
                       ?? new List<WireTimer>();
            _lastSent.Clear();
            foreach (var w in list)
            {
                if (w.Deleted == true)
                {
                    if (Guid.TryParse(w.Id, out var g))
                    {
                        TimerManager.Shared.ApplyRemoteDelete(g);
                    }
                }
                else
                {
                    ApplyRemote(w, initial: true);
                }
            }
            _initialSyncDone = true;
            LastSyncAt = DateTime.Now;
            StatusChanged?.Invoke();
            Flush(); // 本地独有的（离线时创建 / 登录前已有的）推上去
        }
        catch (Exception ex)
        {
            App.Log("sync pull: " + ex.Message);
        }
    }

    private void ApplyRemote(WireTimer w, bool initial)
    {
        _lastSent[w.Id] = w;
        TimerManager.Shared.ApplyRemote(w, silentIfExpired: initial);
        LastSyncAt = DateTime.Now;
    }

    // MARK: - 本地变更 → 服务端

    /// <summary>TimerManager.Persist() 每次变更后调用：去抖后差异推送。未登录时零成本早退。</summary>
    public void LocalChanged()
    {
        if (!_running || !_initialSyncDone || _dispatcher is null)
        {
            return;
        }
        _debounce ??= CreateDebounce();
        _debounce.Stop();
        _debounce.Start();
    }

    private DispatcherQueueTimer CreateDebounce()
    {
        var t = _dispatcher!.CreateTimer();
        t.Interval = TimeSpan.FromMilliseconds(300);
        t.IsRepeating = false;
        t.Tick += (_, _) => Flush();
        return t;
    }

    private async void Flush()
    {
        if (!_running || !_initialSyncDone)
        {
            return;
        }
        var current = TimerManager.Shared.SyncableWire().ToDictionary(w => w.Id);
        var changed = current.Values.Where(w => !_lastSent.TryGetValue(w.Id, out var old) || !old.SameContent(w)).ToList();
        // 历史被 500 条上限裁掉的不算删除，只有未完成的消失才是用户删除
        var removed = _lastSent.Values.Where(w => !current.ContainsKey(w.Id) && w.State != "completed").ToList();
        if (changed.Count == 0 && removed.Count == 0)
        {
            return;
        }
        // 本批次里「服务端还没见过」的 id：被 403 拒绝时从本地撤掉，避免改客户端或
        // 离线攒批后把超额计时器留在本地白用。服务端是唯一权威。
        var newIds = changed.Where(w => !_lastSent.ContainsKey(w.Id)).Select(w => w.Id).ToList();
        foreach (var w in changed) { _lastSent[w.Id] = w; }
        foreach (var w in removed) { _lastSent.Remove(w.Id); }
        try
        {
            if (changed.Count > 0)
            {
                // 服务端在响应里回传当天剩余额度，作为 quota 的唯一校准来源
                var text = await _account.RequestAsync(HttpMethod.Post, "/api/timers", new { timers = changed });
                Entitlements.Shared.ApplyFromResponse(text);
            }
            foreach (var w in removed)
            {
                await _account.RequestAsync(HttpMethod.Delete, "/api/timers/" + w.Id);
            }
            LastSyncAt = DateTime.Now;
            StatusChanged?.Invoke();
        }
        catch (Exception ex)
        {
            App.Log("sync push: " + ex.Message);
            // 403 QUOTA_EXCEEDED：多设备竞态导致超额，按服务端 quota 纠正并提示升级
            if (ex is ApiException { Status: 403 } api)
            {
                Entitlements.Shared.ApplyFromResponse(api.Body);
                TimerManager.Shared.PostMessage(api.Message);
                // 服务端为准：被拒绝的本批新建项不能留在本地
                foreach (var id in newIds)
                {
                    if (Guid.TryParse(id, out var g)) TimerManager.Shared.ApplyRemoteDelete(g);
                }
                Entitlements.RaiseRequireUpgrade();
            }
            // 失败：撤销「已发送」标记，下次变更 / 重连时重试
            foreach (var w in changed) { _lastSent.Remove(w.Id); }
            foreach (var w in removed) { _lastSent[w.Id] = w; }
        }
    }
}
