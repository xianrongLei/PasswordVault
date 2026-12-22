using System.Text;
using PasswordVault.Core.Configuration;
using PasswordVault.Infrastructure.Configuration;
using PasswordVault.Infrastructure.Storage;

namespace PasswordVault.Core.Tests;

public class ConfigLoaderTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "passwordvault-test-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public void 首次加载生成默认配置并监听回环地址()
    {
        var paths = new AppPaths(_dir);
        var options = ConfigLoader.Load(paths);

        Assert.True(File.Exists(paths.ConfigFile));
        Assert.Equal("127.0.0.1", options.Api.Host);
        Assert.Equal(18765, options.Api.Port);
        Assert.True(options.Api.RequireAuthentication);
        Assert.Equal(15, options.Vault.AutoLockMinutes);
        Assert.Equal(30, options.Clipboard.ClearAfterSeconds);
    }

    [Fact]
    public void 非回环Host被强制改回127点0点0点1()
    {
        var paths = new AppPaths(_dir);
        paths.EnsureDirectories();
        File.WriteAllText(paths.ConfigFile, """{ "Api": { "Host": "0.0.0.0" } }""");

        var options = ConfigLoader.Load(paths);
        Assert.Equal("127.0.0.1", options.Api.Host);
    }

    [Fact]
    public void 非法端口回退到默认端口()
    {
        var paths = new AppPaths(_dir);
        paths.EnsureDirectories();
        File.WriteAllText(paths.ConfigFile, """{ "Api": { "Port": 99999 } }""");

        var options = ConfigLoader.Load(paths);
        Assert.Equal(18765, options.Api.Port);
    }

    [Fact]
    public void 自定义自动锁定分钟数在范围内保留_越界回退默认()
    {
        var paths = new AppPaths(_dir);
        paths.EnsureDirectories();
        File.WriteAllText(paths.ConfigFile, """{ "Vault": { "AutoLockMinutes": 7 } }""");
        Assert.Equal(7, ConfigLoader.Load(paths).Vault.AutoLockMinutes);

        File.WriteAllText(paths.ConfigFile, """{ "Vault": { "AutoLockMinutes": 99999 } }""");
        Assert.Equal(15, ConfigLoader.Load(paths).Vault.AutoLockMinutes);
    }

    [Fact]
    public void 全局快捷键默认开启_可被配置显式关闭()
    {
        // 默认必须开启：按键未被其它软件占用时全局快捷键应直接可用（用户实测反馈）
        Assert.True(new AppOptions().Hotkeys.GlobalEnabled);

        var paths = new AppPaths(_dir);
        paths.EnsureDirectories();
        File.WriteAllText(paths.ConfigFile, """{ "Hotkeys": { "GlobalEnabled": false } }""");
        Assert.False(ConfigLoader.Load(paths).Hotkeys.GlobalEnabled);
    }

    [Fact]
    public void 中文路径与UTF8配置正常加载()
    {
        var dir = Path.Combine(_dir, "密码库数据");
        var paths = new AppPaths(dir);
        paths.EnsureDirectories();
        File.WriteAllText(
            paths.ConfigFile,
            """{ "Api": { "Host": "127.0.0.1", "Port": 18900 }, "Vault": { "AutoLockMinutes": 10 } }""",
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

        var options = ConfigLoader.Load(paths);

        Assert.Equal(18900, options.Api.Port);
        Assert.Equal(10, options.Vault.AutoLockMinutes);
        Assert.True(Directory.Exists(Path.Combine(dir, "data")));
    }

    [Fact]
    public void 主题默认跟随系统且非法值回退()
    {
        var paths = new AppPaths(_dir);
        Assert.Equal("system", ConfigLoader.Load(paths).Ui.Theme);

        var dir2 = Path.Combine(_dir, "theme");
        var paths2 = new AppPaths(dir2);
        paths2.EnsureDirectories();
        File.WriteAllText(paths2.ConfigFile, """{ "Ui": { "Theme": "DARK" } }""");
        Assert.Equal("dark", ConfigLoader.Load(paths2).Ui.Theme);

        File.WriteAllText(paths2.ConfigFile, """{ "Ui": { "Theme": "neon" } }""");
        Assert.Equal("system", ConfigLoader.Load(paths2).Ui.Theme);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_dir))
            {
                Directory.Delete(_dir, recursive: true);
            }
        }
        catch
        {
            // 忽略临时目录清理失败
        }
    }
}
