using System.Globalization;
using System.Windows;

namespace PasswordVault.Desktop;

/// <summary>
/// 运行时语言切换（与 ThemeManager 同套路：整字典替换 Application 级字符串字典）。
/// XAML 文案一律 DynamicResource 引用 StrNNN 键；代码文案经 T(key) 取当前语言。
/// </summary>
public static class LocaleManager
{
    public const string ZhDict = "Strings/Strings.zh.xaml";
    public const string EnDict = "Strings/Strings.en.xaml";

    /// <summary>system | zh | en（配置存原始字符串，system=跟随系统 UI 语言）。</summary>
    public static string Mode { get; private set; } = "system";

    /// <summary>语言切换事件：窗口订阅后刷新代码侧文案（XAML DynamicResource 自动更新）。</summary>
    public static event Action? LanguageChanged;

    public static string Parse(string? mode)
    {
        var m = (mode ?? string.Empty).Trim().ToLowerInvariant();
        return m is "zh" or "en" ? m : "system";
    }

    public static bool IsEnglish => Effective() == "en";

    public static void Apply(string mode)
    {
        Mode = Parse(mode);
        var app = Application.Current;
        if (app is null)
        {
            return;
        }

        var source = new Uri(
            $"pack://application:,,,/PasswordVault;component/{(Effective() == "en" ? EnDict : ZhDict)}");
        var dicts = app.Resources.MergedDictionaries;
        for (var i = 0; i < dicts.Count; i++)
        {
            if (dicts[i].Source?.OriginalString.Replace('\\', '/').Contains("Strings/Strings.", StringComparison.OrdinalIgnoreCase) == true)
            {
                dicts[i] = new ResourceDictionary { Source = source };
                break;
            }
        }

        LanguageChanged?.Invoke();
    }

    /// <summary>取当前语言文案；键缺失时回退键名（绝不返回空串掩盖漏键）。</summary>
    public static string T(string key)
    {
        var value = Application.Current?.TryFindResource(key) as string;
        if (value is not null)
        {
            return value;
        }

        // 无 Application 的场合（单元测试直跑 VM）：兜底中文默认字典，保证返回真实文案而非键名。
        try
        {
            var fallback = Fallback;
            return fallback.Contains(key) ? fallback[key] as string ?? key : key;
        }
        catch (Exception)
        {
            return key;
        }
    }

    private static ResourceDictionary? _fallback;

    private static ResourceDictionary Fallback =>
        _fallback ??= new ResourceDictionary { Source = new Uri($"pack://application:,,,/PasswordVault;component/{ZhDict}") };

    private static string Effective() =>
        Mode == "system"
            ? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "zh" : "en")
            : Mode;
}
