using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.UI.Dispatching;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace AnchorWindows.Services;

public enum SoundKind
{
    Drag,
    Pong,
    Notification,
    Focus,
}

/// <summary>
/// 音效（对标 Mac SoundManager）。bundle 里三段素材原样搬成 WAV：
/// drag-sound（0.066s 滴声）、Pong（0.85s 心跳）、Funky（1.69s 可循环）。
/// 短素材循环靠定时器按节奏重播，长素材才用 MediaPlayer 的无缝循环。
/// </summary>
public sealed class SoundService
{
    public static SoundService Shared { get; } = new();

    private const double FocusVolume = 0.6;
    private const double TickMinInterval = 0.045;
    private const double OneShotMinInterval = 0.08;

    private readonly Dictionary<SoundKind, MediaPlayer?> _warm = new();
    private readonly List<MediaPlayer> _tickPool = new();
    private int _tickIndex;
    private double _lastTickTime;
    private readonly Dictionary<SoundKind, double> _lastOneShot = new();

    private MediaPlayer? _focusPlayer;
    private bool _focusLoopActive;
    private SoundKind? _focusLoopAsset;
    private double _focusLoopRate = 1;
    private DispatcherQueueTimer? _focusTimer;
    private DispatcherQueue? _dispatcher;

    private SoundService()
    {
    }

    private static string AssetPath(SoundKind kind) => kind switch
    {
        SoundKind.Drag => Path.Combine(AppContext.BaseDirectory, "Sounds", "drag.wav"),
        SoundKind.Pong => Path.Combine(AppContext.BaseDirectory, "Sounds", "pong.wav"),
        _ => Path.Combine(AppContext.BaseDirectory, "Sounds", "funky.wav"),
    };

    private static double LoopInterval(SoundKind kind) => kind switch
    {
        SoundKind.Drag => 1.0,   // Ticking：一秒一滴
        SoundKind.Pong => 0.9,   // Heart Beat：略长于素材，留出心跳间隙
        _ => 0,                  // Funky 可无缝循环
    };

    /// <summary>启动期预解码，避免首次点击时同步初始化阻塞动画首帧。</summary>
    public void WarmUp()
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        foreach (var kind in new[] { SoundKind.Drag, SoundKind.Pong, SoundKind.Focus })
        {
            _warm[kind] = TryCreate(kind);
        }

        for (var i = 0; i < 4; i++)
        {
            var player = TryCreate(SoundKind.Drag);
            if (player is not null)
            {
                _tickPool.Add(player);
            }
        }
    }

    private static MediaPlayer? TryCreate(SoundKind kind)
    {
        try
        {
            var path = AssetPath(kind);
            if (!File.Exists(path))
            {
                return null;
            }

            var player = new MediaPlayer
            {
                AutoPlay = false,
                Volume = kind == SoundKind.Focus ? FocusVolume : 1.0,
                Source = MediaSource.CreateFromUri(new Uri(path)),
            };
            player.CommandManager.IsEnabled = false;
            return player;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>拉伸逐格滴声：分钟数每变化一格触发一次，45ms 节流，4 个播放器轮转。</summary>
    public void PlayStretchTick()
    {
        var now = Environment.TickCount64 / 1000.0;
        if (now - _lastTickTime < TickMinInterval)
        {
            return;
        }
        _lastTickTime = now;

        if (_tickPool.Count == 0)
        {
            Play(SoundKind.Drag);
            return;
        }

        var player = _tickPool[_tickIndex++ % _tickPool.Count];
        try
        {
            player.PlaybackSession.Position = TimeSpan.Zero;
            player.Play();
        }
        catch
        {
        }
    }

    /// <summary>
    /// 专注音效循环：只有「已提交、正在计时的 Task」才响。短素材按间隔重播，
    /// Funky 直接 IsLoopingEnabled；换选 / 改速率时重启播放器。
    /// </summary>
    public void StartFocusLoop(SoundKind asset, double rate = 1.0)
    {
        var clampedRate = Math.Clamp(rate, 0.5, 2.0);
        var interval = LoopInterval(asset);
        var loopInterval = interval <= 0 ? 0 : interval / clampedRate;
        var stillPlaying = interval <= 0
            ? _focusPlayer?.PlaybackSession.PlaybackState == MediaPlaybackState.Playing
            : _focusTimer?.IsRunning == true;
        if (_focusLoopActive && _focusLoopAsset == asset
            && Math.Abs(_focusLoopRate - clampedRate) < 0.001 && stillPlaying)
        {
            return;
        }

        StopFocusLoop();

        var player = TryCreate(asset);
        if (player is null)
        {
            return;
        }

        try
        {
            player.IsLoopingEnabled = interval <= 0;
            player.Volume = FocusVolume;
            player.PlaybackSession.PlaybackRate = clampedRate;
            player.Play();
        }
        catch
        {
            return;
        }

        _focusPlayer = player;
        _focusLoopAsset = asset;
        _focusLoopRate = clampedRate;
        _focusLoopActive = true;

        if (loopInterval > 0 && _dispatcher is not null)
        {
            var timer = _dispatcher.CreateTimer();
            timer.Interval = TimeSpan.FromSeconds(loopInterval);
            timer.IsRepeating = true;
            timer.Tick += (_, _) =>
            {
                if (!_focusLoopActive || _focusLoopAsset != asset || _focusPlayer is null)
                {
                    return;
                }
                try
                {
                    _focusPlayer.PlaybackSession.Position = TimeSpan.Zero;
                    _focusPlayer.Play();
                }
                catch
                {
                }
            };
            timer.Start();
            _focusTimer = timer;
        }
    }

    public void StopFocusLoop()
    {
        _focusTimer?.Stop();
        _focusTimer = null;
        _focusLoopActive = false;
        _focusLoopAsset = null;
        _focusLoopRate = 1;
        try
        {
            _focusPlayer?.Pause();
            _focusPlayer?.Dispose();
        }
        catch
        {
        }
        _focusPlayer = null;
    }

    /// <summary>一次性音效：同一个短音 80ms 内只出一声，挡重复命中。</summary>
    public void Play(SoundKind kind)
    {
        var now = Environment.TickCount64 / 1000.0;
        if (_lastOneShot.TryGetValue(kind, out var last) && now - last < OneShotMinInterval)
        {
            return;
        }
        _lastOneShot[kind] = now;

        var asset = kind == SoundKind.Notification ? SoundKind.Focus : kind;
        if (_warm.TryGetValue(asset, out var warm) && warm is not null)
        {
            try
            {
                warm.PlaybackSession.Position = TimeSpan.Zero;
                warm.Play();
                return;
            }
            catch
            {
            }
        }

        var player = TryCreate(asset);
        try
        {
            player?.Play();
        }
        catch
        {
        }
    }
}

/// <summary>
/// 触觉反馈：Windows 没有 NSHapticFeedbackManager 的等价物，
/// 保留调用点让「声音与触感」开关的语义与 Mac 一致（见设置项说明）。
/// </summary>
public static class Haptics
{
    public static void Tick()
    {
    }

    public static void Impact()
    {
    }
}
