using Microsoft.Win32;

namespace PasswordVault.Infrastructure.Storage;

/// <summary>
/// 用户数据目录布局（规格书 11.3）：默认 %LOCALAPPDATA%\PasswordVault\{data,backups,logs,config}。
/// 可在注册表 HKCU\Software\PasswordVault 的 DataRoot（REG_SZ）指定其它根位置
/// （例如 NAS 同步盘），实际根目录 = DataRoot\PasswordVault。
/// 引导指针放注册表是因为配置文件本身位于数据目录内，必须有一个固定位置能定位它。
/// 程序目录与用户数据完全分离，支持中文路径。
/// </summary>
public sealed class AppPaths
{
    public const string AppFolderName = "PasswordVault";

    /// <summary>数据根位置引导键（HKCU）。</summary>
    public const string BootstrapKeyPath = @"Software\PasswordVault";

    public const string DataRootValueName = "DataRoot";

    public string Root { get; }
    public string Data { get; }
    public string Backups { get; }
    public string Logs { get; }
    public string Config { get; }

    public string DbFile => Path.Combine(Data, "vault.db");
    public string ConfigFile => Path.Combine(Config, "appsettings.json");

    public AppPaths(string root)
    {
        Root = Path.GetFullPath(root);
        Data = Path.Combine(Root, "data");
        Backups = Path.Combine(Root, "backups");
        Logs = Path.Combine(Root, "logs");
        Config = Path.Combine(Root, "config");
    }

    public static AppPaths CreateDefault() => new(ResolveRoot());

    /// <summary>
    /// 解析数据根：注册表 DataRoot 有效且可建目录 → DataRoot\PasswordVault；
    /// 未配置或不可用（如盘符缺失）→ 回退 %LOCALAPPDATA%\PasswordVault。
    /// </summary>
    private static string ResolveRoot()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(BootstrapKeyPath, writable: false);
            if (key?.GetValue(DataRootValueName) is string configured &&
                configured.Trim().Length > 0)
            {
                var root = Path.Combine(configured.Trim(), AppFolderName);
                Directory.CreateDirectory(root);
                return root;
            }
        }
        catch (Exception)
        {
            // 配置的盘/目录不可写（NAS 未挂载等）：回退默认位置，启动不失败
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            AppFolderName);
    }

    public void EnsureDirectories()
    {
        foreach (var dir in new[] { Root, Data, Backups, Logs, Config })
        {
            Directory.CreateDirectory(dir);
        }
    }
}
