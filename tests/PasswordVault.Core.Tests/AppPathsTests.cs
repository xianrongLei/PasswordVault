using PasswordVault.Infrastructure.Storage;

namespace PasswordVault.Core.Tests;

public class AppPathsTests
{
    [Fact]
    public void 目录布局与文件名符合规格书()
    {
        var paths = new AppPaths(@"C:\测试\PasswordVault");

        Assert.Equal(Path.Combine(@"C:\测试\PasswordVault", "data"), paths.Data);
        Assert.Equal(Path.Combine(@"C:\测试\PasswordVault", "backups"), paths.Backups);
        Assert.Equal(Path.Combine(@"C:\测试\PasswordVault", "logs"), paths.Logs);
        Assert.Equal(Path.Combine(@"C:\测试\PasswordVault", "config"), paths.Config);
        Assert.Equal(Path.Combine(paths.Data, "vault.db"), paths.DbFile);
        Assert.Equal(Path.Combine(paths.Config, "appsettings.json"), paths.ConfigFile);
    }

    [Fact]
    public void 默认数据目录遵循注册表引导否则LocalAppData()
    {
        string? dataRoot = null;
        using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                   AppPaths.BootstrapKeyPath, writable: false))
        {
            dataRoot = key?.GetValue(AppPaths.DataRootValueName) as string;
        }

        var expected = string.IsNullOrWhiteSpace(dataRoot)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PasswordVault")
            : Path.Combine(dataRoot.Trim(), "PasswordVault");

        Assert.Equal(expected, AppPaths.CreateDefault().Root);
    }
}
