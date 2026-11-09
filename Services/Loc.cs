using System;
using System.Globalization;
using System.Text;

namespace AnchorWindows.Services;

public enum AppLanguage
{
    System,
    English,
    Chinese,
}

/// <summary>
/// 取当前语言文案。键就是英文原文（与 Mac Localizable.xcstrings 的 source 一致），
/// 中文查 <see cref="StringsZh"/>；找不到时回退英文键本身。
/// 带参数的文案沿用 printf 占位符（%lld / %@），这里转成 .NET 的 {0}。
/// </summary>
public static class Loc
{
    public static AppLanguage Language { get; set; } = AppLanguage.System;

    public static bool IsChinese => Language == AppLanguage.Chinese
        || (Language == AppLanguage.System
            && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName is "zh");

    public static string T(string key)
    {
        if (IsChinese && StringsZh.Map.TryGetValue(key, out var zh))
        {
            return zh;
        }
        return key;
    }

    public static string T(string key, params object[] args)
    {
        if (args.Length == 0)
        {
            return T(key);
        }
        return string.Format(ConvertFormat(T(key)), args);
    }

    /// <summary>把 printf 风格占位符（%lld/%ld/%d/%i/%@/%s/%f/%%）转成 {n}。</summary>
    private static string ConvertFormat(string format)
    {
        var sb = new StringBuilder(format.Length + 8);
        int arg = 0;
        for (int i = 0; i < format.Length; i++)
        {
            char c = format[i];
            if (c == '%' && i + 1 < format.Length)
            {
                if (format[i + 1] == '%')
                {
                    sb.Append('%');
                    i++;
                    continue;
                }

                int j = i + 1;
                while (j < format.Length && (format[j] == 'l' || format[j] == 'h'))
                {
                    j++;
                }
                if (j < format.Length)
                {
                    j++;
                }
                sb.Append('{').Append(arg++).Append('}');
                i = j - 1;
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString();
    }
}
