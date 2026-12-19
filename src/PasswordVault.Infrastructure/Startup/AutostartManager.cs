using Microsoft.Win32;

namespace PasswordVault.Infrastructure.Startup;

/// <summary>
/// Windows 自启动管理：写入 HKCU\Software\Microsoft\Windows\CurrentVersion\Run，
/// 当前用户登录时启动，不需要管理员权限，用户可通过配置 Startup.Autostart=false 关闭。
///
/// 说明：规格书 7.6 首选任务计划程序，但实测本机（非提升的标准用户令牌）在
/// 任务计划根目录创建任务返回“拒绝访问”，且登录后的应用进程同样非提升，
/// 无法在运行期注册计划任务。HKCU Run 键是“当前用户登录时启动”的标准等效机制，
/// 满足全部功能要求（登录触发、当前用户、无需管理员、可关闭）。
/// </summary>
public static class AutostartManager
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    /// <summary>Run 键中的值名称（任务名）。</summary>
    public const string ValueName = "PasswordVault";

    /// <summary>自启动项是否已注册。</summary>
    public static bool IsRegistered()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
        return key?.GetValue(ValueName) is not null;
    }

    /// <summary>
    /// 按期望状态写入/删除自启动项。
    /// enabled=true：确保存在（路径变化时更新）；enabled=false：确保不存在。
    /// </summary>
    public static bool EnsureRegistered(string exePath, bool enabled)
    {
        if (!enabled)
        {
            return Unregister();
        }

        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        // --silent：开机自启时静默启动（只挂托盘图标，不弹主窗口）；手动双击 exe 仍正常开窗
        key.SetValue(ValueName, $"\"{exePath}\" --silent", RegistryValueKind.String);
        return true;
    }

    public static bool Unregister()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true);
        if (key?.GetValue(ValueName) is null)
        {
            return true;
        }

        key.DeleteValue(ValueName, throwOnMissingValue: false);
        return true;
    }
}
