using Microsoft.Win32;

namespace PasswordVault.Infrastructure.Storage;

/// <summary>
/// 数据根位置管理：注册表 HKCU\Software\PasswordVault\DataRoot（REG_SZ）为引导指针，
/// 实际数据根 = DataRoot\PasswordVault；未配置时默认 %LOCALAPPDATA%\PasswordVault。
/// 设置页「迁移并应用」= 复制整棵数据树到新位置 + 写注册表，重启后生效。
/// </summary>
public static class DataRootMover
{
    /// <summary>读取配置的 DataRoot（未配置返回 null）。</summary>
    public static string? GetConfiguredRoot()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                AppPaths.BootstrapKeyPath, writable: false);
            return key?.GetValue(AppPaths.DataRootValueName) as string;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>写入/清除注册表 DataRoot；null 或空白 = 恢复默认位置。</summary>
    public static void SetConfiguredRoot(string? root)
    {
        using var key = Registry.CurrentUser.CreateSubKey(AppPaths.BootstrapKeyPath);
        if (string.IsNullOrWhiteSpace(root))
        {
            key.DeleteValue(AppPaths.DataRootValueName, throwOnMissingValue: false);
        }
        else
        {
            key.SetValue(AppPaths.DataRootValueName, root.Trim(), RegistryValueKind.String);
        }
    }

    /// <summary>
    /// 递归复制整棵数据目录树（覆盖同名文件）；返回复制/跳过文件数。
    /// 个别文件被占用（如运行中的 WAL/日志）跳过而不中断——重启后以新位置为准。
    /// </summary>
    public static (int Copied, int Skipped) CopyTree(string sourceRoot, string targetRoot)
    {
        if (!Directory.Exists(sourceRoot))
        {
            return (0, 0);
        }

        var copied = 0;
        var skipped = 0;
        foreach (var source in Directory.EnumerateFiles(sourceRoot, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(sourceRoot, source);
            var target = Path.Combine(targetRoot, relative);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target, overwrite: true);
                copied++;
            }
            catch (IOException)
            {
                skipped++;
            }
            catch (UnauthorizedAccessException)
            {
                skipped++;
            }
        }

        return (copied, skipped);
    }
}
