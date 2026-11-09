using System;

namespace AnchorWindows.Controls;

/// <summary>
/// 与 Mac 端 timingCurve 一一对应的补间：给定三次贝塞尔控制点，
/// 每帧按时间求值。过冲曲线（y1 &gt; 1）会像 SwiftUI 一样越过终值再回落。
/// </summary>
public sealed class Tween
{
    public bool Active { get; private set; }
    public double Value { get; private set; }
    public double From { get; private set; }
    public double To { get; private set; }
    public double Duration { get; private set; }
    public double StartTime { get; private set; }
    public double X1 { get; private set; }
    public double Y1 { get; private set; }
    public double X2 { get; private set; }
    public double Y2 { get; private set; }

    public void Begin(double from, double to, double duration,
        double x1, double y1, double x2, double y2, double now)
    {
        From = from;
        To = to;
        Value = from;
        Duration = Math.Max(0.0001, duration);
        X1 = x1;
        Y1 = y1;
        X2 = x2;
        Y2 = y2;
        StartTime = now;
        Active = true;
    }

    public void Jump(double value)
    {
        Active = false;
        Value = value;
        From = value;
        To = value;
    }

    /// <summary>推进到 now；返回 true 表示本帧数值有变化。</summary>
    public bool Update(double now, out double value)
    {
        if (!Active)
        {
            value = Value;
            return false;
        }
        var u = (now - StartTime) / Duration;
        if (u >= 1)
        {
            Active = false;
            Value = To;
            value = Value;
            return true;
        }
        if (u <= 0)
        {
            value = Value;
            return false;
        }
        var eased = Ease(u, X1, Y1, X2, Y2);
        var next = From + (To - From) * eased;
        var changed = Math.Abs(next - Value) > 1e-6;
        Value = next;
        value = next;
        return changed;
    }

    /// <summary>x(t) = y(t) 的反解：先用牛顿迭代，失败再二分。</summary>
    public static double Ease(double u, double x1, double y1, double x2, double y2)
    {
        double SampleX(double t) => ((1 - 3 * x2 + 3 * x1) * t + (3 * x2 - 6 * x1)) * t * t + 3 * x1 * t;
        double SampleY(double t) => ((1 - 3 * y2 + 3 * y1) * t + (3 * y2 - 6 * y1)) * t * t + 3 * y1 * t;

        var t = u;
        for (var i = 0; i < 6; i++)
        {
            var x = SampleX(t) - u;
            if (Math.Abs(x) < 1e-6)
            {
                return SampleY(t);
            }
            var dx = ((3 - 9 * x2 + 9 * x1) * t + (6 * x2 - 12 * x1)) * t + 3 * x1;
            if (Math.Abs(dx) < 1e-6)
            {
                break;
            }
            t -= x / dx;
        }

        double lo = 0, hi = 1;
        t = u;
        for (var i = 0; i < 24; i++)
        {
            var x = SampleX(t);
            if (Math.Abs(x - u) < 1e-6)
            {
                return SampleY(t);
            }
            if (x < u)
            {
                lo = t;
            }
            else
            {
                hi = t;
            }
            t = (lo + hi) / 2;
        }
        return SampleY(t);
    }
}
