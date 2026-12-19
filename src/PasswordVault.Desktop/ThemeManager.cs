using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace PasswordVault.Desktop;

/// <summary>主题模式：跟随 Windows 系统设置，或强制浅色/深色。</summary>
public enum AppThemeMode
{
    System,
    Light,
    Dark,
}

/// <summary>
/// 运行时主题切换：整字典替换 Themes/Theme.*.xaml 调色板（控件样式全部 DynamicResource 引用，即时生效），
/// 并通过 DWM 把窗口标题栏/边框同步为深色（DWMWA_USE_IMMERSIVE_DARK_MODE）。
/// </summary>
public static class ThemeManager
{
    // 相对 pack URI：解析到包含 App.xaml 的资源程序集（AssemblyName=PasswordVault，勿写死程序集名）
    private const string LightDict = "pack://application:,,,/Themes/Theme.Light.xaml";
    private const string DarkDict = "pack://application:,,,/Themes/Theme.Dark.xaml";

    public static AppThemeMode Mode { get; private set; } = AppThemeMode.System;

    /// <summary>当前实际生效是否为深色（Mode=System 时取决于系统设置）。</summary>
    public static bool IsDark { get; private set; }

    public static AppThemeMode Parse(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "light" => AppThemeMode.Light,
        "dark" => AppThemeMode.Dark,
        _ => AppThemeMode.System,
    };

    /// <summary>应用主题：替换调色板字典并刷新所有已打开窗口的标题栏配色。</summary>
    public static void Apply(AppThemeMode mode)
    {
        Mode = mode;
        IsDark = mode == AppThemeMode.Dark || (mode == AppThemeMode.System && IsSystemDark());

        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var replacement = new ResourceDictionary { Source = new Uri(IsDark ? DarkDict : LightDict) };
        // WPF 资源查找中后合并的字典优先：必须“替换”旧调色板字典的位置，
        // 若只是 Insert(0) 会被 App.xaml 里的原浅色字典压住（表现为深色标题栏 + 浅色内容）。
        var index = IndexOfThemeDictionary(dictionaries);
        if (index >= 0)
        {
            dictionaries[index] = replacement;
        }
        else
        {
            dictionaries.Add(replacement);
        }

        foreach (Window window in Application.Current.Windows)
        {
            ApplyWindowChrome(window);
        }
    }

    /// <summary>定位 App.xaml 中预载的调色板字典（Themes/Theme.*.xaml）。</summary>
    private static int IndexOfThemeDictionary(
        System.Collections.Generic.IList<ResourceDictionary> dictionaries)
    {
        for (var i = 0; i < dictionaries.Count; i++)
        {
            var source = dictionaries[i].Source;
            if (source is not null && source.OriginalString.Contains("/Themes/Theme.", StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// 同步单个窗口的配色与字体。WPF 的隐式 Window 样式只作用于 Window 基类实例
    /// （查找键是元素的精确类型，MainWindow 匹配不到），因此在 SourceInitialized
    /// （句柄已创建、尚未首次渲染，无白闪）集中设置。
    /// </summary>
    public static void ApplyWindowChrome(Window window)
    {
        StyleWindow(window);

        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var on = IsDark ? 1 : 0;
        // 20 = DWMWA_USE_IMMERSIVE_DARK_MODE（1903+）；旧构建回退 19
        if (DwmSetWindowAttribute(handle, 20, ref on, sizeof(int)) != 0)
        {
            DwmSetWindowAttribute(handle, 19, ref on, sizeof(int));
        }
    }

    /// <summary>窗口构造后立即调用：设置主题色资源引用与统一字体（须在首次渲染前）。</summary>
    public static void StyleWindow(Window window)
    {
        window.SetResourceReference(Window.BackgroundProperty, "Brush.Window.Background");
        window.SetResourceReference(Window.ForegroundProperty, "Brush.Text.Primary");
        window.FontFamily = new System.Windows.Media.FontFamily("Microsoft YaHei UI, Segoe UI");
        window.FontSize = 13;
        window.UseLayoutRounding = true;
    }

    private static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 0;
        }
        catch
        {
            return false;
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
