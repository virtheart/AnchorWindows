using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using AnchorWindows.DesignSystem;
using AnchorWindows.Services;
using AnchorWindows.Settings;
using Microsoft.UI.Dispatching;

namespace AnchorWindows.Model;

/// <summary>
/// 对标 Mac TimerManager：负责创建、暂停、完成入库。
/// 0.25s 轮询只为及时触发到期；对外发布的时间 1s 一次，避免整棵 UI 频繁重算。
/// </summary>
public sealed class TimerManager : INotifyPropertyChanged
{
    // 必须声明在 Shared 之前：静态字段按文本顺序初始化，
    // 否则单例构造里的 Load() 会拿到 null 选项（丢字符串枚举）。
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };

    public static TimerManager Shared { get; } = new();

    public List<TimerReminder> Active { get; private set; } = new();
    public List<TimerReminder> History { get; private set; } = new();

    /// <summary>已提交（回车 / ↑）的定时器显示为白色进度圆环；未提交的是编辑中的胶囊。</summary>
    public HashSet<Guid> Submitted { get; } = new();

    public DateTime Now { get; private set; } = DateTime.UtcNow;
    public string? LastMessage { get; private set; }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>任何会影响界面的变更（列表 / 时间 / 提交态 / 提示条）。</summary>
    public event Action? Changed;

    /// <summary>Blur screen notification：由全屏提醒窗口订阅，负责铺满屏幕。</summary>
    public event Action<TimerReminder>? FullScreenReminderRequested;

    private readonly AppSettings _settings = AppSettings.Shared;
    private DispatcherQueueTimer? _ticker;
    private long _lastPublishedSecond;
    private readonly string _storePath;

    private TimerManager()
    {
        var dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AnchorWindows");
        Directory.CreateDirectory(dir);
        _storePath = Path.Combine(dir, "timers.json");
        Load();
        _settings.PropertyChanged += OnSettingsChanged;
    }

    public TimerReminder? Draft => Active.FirstOrDefault(t => !Submitted.Contains(t.Id));

    /// <summary>最近到期优先；暂停项按冻结的剩余时间参与排序。</summary>
    public List<TimerReminder> Rings
    {
        get
        {
            var now = DateTime.UtcNow;
            return Active.Where(t => Submitted.Contains(t.Id))
                .OrderBy(t => t.Remaining(now))
                .ToList();
        }
    }

    public TimerReminder? NextTimer => Active
        .Where(t => t.State == TimerState.Running)
        .OrderBy(t => t.FireDate)
        .FirstOrDefault();

    /// 免费额度按「当日新建次数」算（服务端按账号统计），不再是同时进行中的数量。
    /// 未登录一律不允许创建。
    /// <summary>与服务端口径一致的本地活跃数：已提交、未完成（running / paused）。草稿不计。</summary>
    public int ActiveCount => Active.Count(t => Submitted.Contains(t.Id) && t.State != TimerState.Completed);

    /// <summary>免费版按「同时活跃数量」限制（后台可配，默认 3）；未登录一律不允许创建。</summary>
    public bool CanCreate => Entitlements.Shared.CanCreate(ActiveCount);

    public void Start(DispatcherQueue dispatcher)
    {
        _ticker?.Stop();
        _ticker = dispatcher.CreateTimer();
        _ticker.Interval = TimeSpan.FromMilliseconds(250);
        _ticker.IsRepeating = true;
        _ticker.Tick += (_, _) => Tick();
        _ticker.Start();
        ReconcileOnLaunch();
    }

    public void Stop()
    {
        _ticker?.Stop();
        _ticker = null;
        SoundService.Shared.StopFocusLoop();
    }

    private void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppSettings.PlayFocusSound) or nameof(AppSettings.SoundIndex))
        {
            SyncFocusLoop();
        }
    }

    /// <summary>
    /// 专注音效只跟随「已提交、正在计时的 Task」——草稿还没开始倒计时，不算。
    /// </summary>
    private void SyncFocusLoop()
    {
        var enabled = _settings.PlayFocusSound;
        var hasRunningTask = Active.Any(t =>
            t.State == TimerState.Running && t.Mode == TimerMode.Task && Submitted.Contains(t.Id));
        if (enabled && hasRunningTask)
        {
            var (asset, rate) = FocusSoundMapping((FocusSound)_settings.SoundIndex);
            SoundService.Shared.StartFocusLoop(asset, rate);
        }
        else
        {
            SoundService.Shared.StopFocusLoop();
        }
    }

    private static (SoundKind Asset, double Rate) FocusSoundMapping(FocusSound sound) => sound switch
    {
        FocusSound.Ticking => (SoundKind.Drag, 1.0),
        FocusSound.HeartBeat => (SoundKind.Pong, 1.0),
        FocusSound.Binaural => (SoundKind.Focus, 0.72),
        _ => (SoundKind.Focus, 0.88),
    };

    private void Tick()
    {
        var current = DateTime.UtcNow;
        var second = current.Ticks / TimeSpan.TicksPerSecond;
        var published = false;
        if (second != _lastPublishedSecond)
        {
            _lastPublishedSecond = second;
            Now = current;
            OnPropertyChanged(nameof(Now));
            published = true;
        }

        var changed = false;
        foreach (var timer in Active.ToList())
        {
            if (timer.State != TimerState.Running || timer.FireDate > current)
            {
                continue;
            }

            timer.State = TimerState.Completed;
            timer.CompletedAt = current;
            History.Insert(0, Clone(timer));
            if (_settings.UsesBlurScreenNotification)
            {
                FullScreenReminderRequested?.Invoke(timer);
            }
            else
            {
                ToastService.Fire(Loc.T("Timer finished"), timer.DisplayTitle, _settings.PlayNotificationSound);
            }
            if (_settings.PlayNotificationSound)
            {
                SoundService.Shared.Play(SoundKind.Notification);
            }
            if (_settings.HapticFeedback)
            {
                Haptics.Impact();
            }
            changed = true;
            SetLastMessage(Loc.T("%@ completed", timer.DisplayTitle));
        }

        if (changed)
        {
            Active.RemoveAll(t => t.State == TimerState.Completed);
            Persist();
        }

        if (changed || published)
        {
            Changed?.Invoke();
        }
    }

    public bool Create(string title, double duration, TimerMode mode)
    {
        if (!AccountService.Shared.IsSignedIn)
        {
            SetLastMessage(Loc.T("Sign in to create reminders"));
            Entitlements.RaiseRequireSignIn();
            return false;
        }
        if (!CanCreate)
        {
            var e = Entitlements.Shared;
            SetLastMessage(Loc.T(
                "Free plan supports up to %lld active reminders. Upgrade to PRO for unlimited.",
                e.ActiveLimit ?? e.FreeActiveLimit));
            Entitlements.RaiseRequireUpgrade();
            return false;
        }
        if (duration <= 0)
        {
            return false;
        }

        var timer = new TimerReminder((title ?? string.Empty).Trim(), duration, mode);
        Active.Add(timer);
        SetLastMessage(null);
        Persist();
        if (_settings.HapticFeedback)
        {
            Haptics.Tick();
        }
        Changed?.Invoke();
        return true;
    }

    public void Delete(Guid id)
    {
        Active.RemoveAll(t => t.Id == id);
        Submitted.Remove(id);
        Persist();
        Changed?.Invoke();
    }

    public void SetMode(Guid id, TimerMode mode)
    {
        var timer = Active.FirstOrDefault(t => t.Id == id);
        if (timer is null)
        {
            return;
        }
        timer.Mode = mode;
        Persist();
        Changed?.Invoke();
    }

    public void Submit(Guid id, string title, TimerMode mode)
    {
        var timer = Active.FirstOrDefault(t => t.Id == id);
        if (timer is null)
        {
            return;
        }
        timer.Title = (title ?? string.Empty).Trim();
        timer.Mode = mode;
        // 活跃数按「已提交 + 未完成」统计，提交后自然 +1，不需要额外记账
        Submitted.Add(id);
        Persist();
        Changed?.Invoke();
    }

    /// <summary>点「+」直接创建一个默认 1 分钟定时器（不是弹创建面板）。</summary>
    public void CreateDefault()
    {
        var mode = _settings.DefaultCreationType == 1 ? TimerMode.Task : TimerMode.Reminder;
        Create(string.Empty, 60, mode);
    }

    /// <summary>拉伸手柄 / 手动输入调整时长。</summary>
    public void UpdateDuration(Guid id, int minutes)
    {
        var timer = Active.FirstOrDefault(t => t.Id == id);
        if (timer is null)
        {
            return;
        }
        var clamped = Math.Clamp(minutes, 1, DMDesign.MaxManualMinutes);
        timer.Duration = clamped * 60.0;
        timer.FireDate = DateTime.UtcNow.AddSeconds(timer.Duration);
        Persist();
        Changed?.Invoke();
    }

    /// <summary>暂停冻结剩余时间；继续时按冻结值重算 fireDate，而不是接着旧的绝对时间。</summary>
    public void TogglePause(Guid id)
    {
        var timer = Active.FirstOrDefault(t => t.Id == id);
        if (timer is null)
        {
            return;
        }

        switch (timer.State)
        {
            case TimerState.Running:
                timer.PausedRemaining = timer.Remaining(DateTime.UtcNow);
                timer.State = TimerState.Paused;
                break;
            case TimerState.Paused:
                var remaining = timer.PausedRemaining ?? timer.Duration;
                timer.State = TimerState.Running;
                timer.FireDate = DateTime.UtcNow.AddSeconds(remaining);
                timer.PausedRemaining = null;
                break;
            default:
                return;
        }

        if (_settings.HapticFeedback)
        {
            Haptics.Tick();
        }
        Persist();
        Changed?.Invoke();
    }

    public void ClearHistory()
    {
        if (History.Count == 0)
        {
            return;
        }
        History.Clear();
        Persist();
        Changed?.Invoke();
    }

    public void ClearMessage()
    {
        if (LastMessage is null)
        {
            return;
        }
        LastMessage = null;
        OnPropertyChanged(nameof(LastMessage));
        Changed?.Invoke();
    }

    /// <summary>重启后把过期但仍留在列表里的定时器补记为完成。</summary>
    public void ReconcileOnLaunch()
    {
        var current = DateTime.UtcNow;
        var changed = false;
        foreach (var timer in Active.ToList())
        {
            if (timer.State != TimerState.Running || timer.FireDate > current)
            {
                continue;
            }
            timer.State = TimerState.Completed;
            timer.CompletedAt = timer.FireDate;
            History.Insert(0, Clone(timer));
            changed = true;
        }
        if (changed)
        {
            Active.RemoveAll(t => t.State == TimerState.Completed);
            Persist();
            Changed?.Invoke();
        }
    }

    // MARK: - 账号同步（见 SyncService）

    /// <summary>需要上传的计时器：已提交的进行中项 + 全部历史。未提交的胶囊草稿不同步。</summary>
    public List<WireTimer> SyncableWire() =>
        Active.Where(t => Submitted.Contains(t.Id)).Concat(History).Select(ToWire).ToList();

    private static long Ms(DateTime utc)
    {
        var u = utc.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(utc, DateTimeKind.Utc) : utc.ToUniversalTime();
        return new DateTimeOffset(u).ToUnixTimeMilliseconds();
    }

    private static DateTime FromMs(long ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;

    private static WireTimer ToWire(TimerReminder t) => new()
    {
        Id = t.Id.ToString().ToLowerInvariant(),
        Title = t.Title ?? string.Empty,
        Duration = t.Duration,
        CreatedAt = Ms(t.CreatedAt),
        FireDate = Ms(t.FireDate),
        Mode = t.Mode == TimerMode.Task ? "Task" : "Reminder",
        State = t.State.ToString().ToLowerInvariant(),
        PausedRemaining = t.PausedRemaining,
        CompletedAt = t.CompletedAt.HasValue ? Ms(t.CompletedAt.Value) : null,
    };

    /// <summary>应用来自其他设备的变更（不会回传：SyncService 已先记下该版本）。</summary>
    /// <param name="silentIfExpired">首次全量合并时，已过期的进行中项直接记为完成，不补发通知。</param>
    public void ApplyRemote(WireTimer w, bool silentIfExpired)
    {
        if (!Guid.TryParse(w.Id, out var id))
        {
            return;
        }
        var t = new TimerReminder
        {
            Id = id,
            Title = w.Title,
            Duration = w.Duration,
            CreatedAt = FromMs(w.CreatedAt),
            FireDate = FromMs(w.FireDate),
            Mode = w.Mode == "Task" ? TimerMode.Task : TimerMode.Reminder,
            State = w.State switch { "paused" => TimerState.Paused, "completed" => TimerState.Completed, _ => TimerState.Running },
            PausedRemaining = w.PausedRemaining,
            CompletedAt = w.CompletedAt.HasValue ? FromMs(w.CompletedAt.Value) : null,
        };
        if (t.State == TimerState.Running && t.FireDate <= DateTime.UtcNow && silentIfExpired)
        {
            t.State = TimerState.Completed;
            t.CompletedAt = t.FireDate;
        }
        Active.RemoveAll(x => x.Id == id);
        History.RemoveAll(x => x.Id == id);
        if (t.State == TimerState.Completed)
        {
            Submitted.Remove(id);
            History.Add(t);
            History = History.OrderByDescending(x => x.CompletedAt ?? x.FireDate).ToList();
        }
        else
        {
            Active.Add(t);
            Submitted.Add(id);
        }
        Persist();
        Changed?.Invoke();
    }

    public void ApplyRemoteDelete(Guid id)
    {
        var had = Active.Any(t => t.Id == id) || History.Any(t => t.Id == id);
        if (!had)
        {
            return;
        }
        Active.RemoveAll(t => t.Id == id);
        History.RemoveAll(t => t.Id == id);
        Submitted.Remove(id);
        Persist();
        Changed?.Invoke();
    }

    /// <summary>显示一条提示（如管理员公告）。</summary>
    public void PostMessage(string message)
    {
        SetLastMessage(message);
        Changed?.Invoke();
    }

    private void SetLastMessage(string? message)
    {
        LastMessage = message;
        OnPropertyChanged(nameof(LastMessage));
    }

    private void Persist()
    {
        SyncFocusLoop();
        if (History.Count > 500)
        {
            History = History.Take(500).ToList();
        }
        try
        {
            var store = new Store
            {
                Active = Active,
                History = History,
                Submitted = Submitted.ToList(),
            };
            File.WriteAllText(_storePath, JsonSerializer.Serialize(store, JsonOptions));
        }
        catch (Exception ex)
        {
            App.Log($"timers save failed: {ex}");
        }
        // 账号同步：去抖 + 差异推送；未登录时是零成本的早退
        SyncService.Shared.LocalChanged();
        OnPropertyChanged(nameof(Active));
        OnPropertyChanged(nameof(History));
        OnPropertyChanged(nameof(Draft));
        OnPropertyChanged(nameof(Rings));
        OnPropertyChanged(nameof(NextTimer));
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_storePath))
            {
                return;
            }
            var store = JsonSerializer.Deserialize<Store>(File.ReadAllText(_storePath), JsonOptions);
            if (store is null)
            {
                return;
            }
            Active = store.Active ?? new List<TimerReminder>();
            History = store.History ?? new List<TimerReminder>();
            Submitted.Clear();
            foreach (var id in store.Submitted ?? new List<Guid>())
            {
                Submitted.Add(id);
            }
        }
        catch (Exception ex)
        {
            App.Log("load FAILED " + ex);
            Active = new List<TimerReminder>();
            History = new List<TimerReminder>();
        }
    }

    private static TimerReminder Clone(TimerReminder source) => new()
    {
        Id = source.Id,
        Title = source.Title,
        Duration = source.Duration,
        CreatedAt = source.CreatedAt,
        FireDate = source.FireDate,
        Mode = source.Mode,
        State = source.State,
        PausedRemaining = source.PausedRemaining,
        CompletedAt = source.CompletedAt,
    };

    private sealed class Store
    {
        public List<TimerReminder>? Active { get; set; }
        public List<TimerReminder>? History { get; set; }
        public List<Guid>? Submitted { get; set; }
    }

    private void OnPropertyChanged(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
