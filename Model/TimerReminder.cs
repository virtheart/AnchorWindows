using System;
using System.Text.Json.Serialization;
using AnchorWindows.Services;

namespace AnchorWindows.Model;

public enum TimerMode
{
    Reminder,
    Task,
}

public enum TimerState
{
    Running,
    Paused,
    Completed,
}

/// <summary>
/// 一个计时器同时可以是提醒或任务。时间一律用 UTC 存档 / 比较，展示时才转本地时区。
/// </summary>
public sealed class TimerReminder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Title { get; set; } = string.Empty;
    /// <summary>总时长（秒）。</summary>
    public double Duration { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime FireDate { get; set; }
    public TimerMode Mode { get; set; }
    public TimerState State { get; set; }
    public double? PausedRemaining { get; set; }
    public DateTime? CompletedAt { get; set; }

    public TimerReminder()
    {
    }

    public TimerReminder(string title, double duration, TimerMode mode = TimerMode.Reminder, TimerState state = TimerState.Running)
    {
        Title = title;
        Duration = duration;
        CreatedAt = DateTime.UtcNow;
        FireDate = CreatedAt.AddSeconds(duration);
        Mode = mode;
        State = state;
    }

    public double Remaining(DateTime utcNow)
    {
        if (State == TimerState.Paused && PausedRemaining.HasValue)
        {
            return Math.Max(0, PausedRemaining.Value);
        }
        return Math.Max(0, (FireDate - utcNow).TotalSeconds);
    }

    [JsonIgnore]
    public double Progress
    {
        get
        {
            if (Duration <= 0)
            {
                return 0;
            }
            return Math.Clamp(1 - Remaining(DateTime.UtcNow) / Duration, 0, 1);
        }
    }

    [JsonIgnore]
    public string ModeTitle => Loc.T(Mode == TimerMode.Task ? "Task" : "Reminder");

    /// <summary>空标题回退到模式名；旧数据里写死的预设标题也按空处理。</summary>
    [JsonIgnore]
    public string DisplayTitle
    {
        get
        {
            var trimmed = (Title ?? string.Empty).Trim();
            return trimmed.Length == 0 || HasLegacyPlaceholderTitle ? ModeTitle : trimmed;
        }
    }

    [JsonIgnore]
    public bool HasLegacyPlaceholderTitle
    {
        get
        {
            var trimmed = (Title ?? string.Empty).Trim();
            return trimmed is "New Reminder" or "New Task" or "新建提醒" or "新建任务";
        }
    }

    public static string MmSs(double interval)
    {
        int total = (int)Math.Ceiling(Math.Max(0, interval));
        if (total >= 3600)
        {
            return $"{total / 3600}:{(total % 3600) / 60:D2}:{total % 60:D2}";
        }
        return $"{total / 60:D2}:{total % 60:D2}";
    }
}
