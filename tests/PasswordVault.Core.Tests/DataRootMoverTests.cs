using PasswordVault.Infrastructure.Storage;
using Xunit;

namespace PasswordVault.Core.Tests;

public class DataRootMoverTests : IDisposable
{
    private readonly string _src = Path.Combine(
        Path.GetTempPath(), "pv-mover-src-" + Guid.NewGuid().ToString("N"));
    private readonly string _dst = Path.Combine(
        Path.GetTempPath(), "pv-mover-dst-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        foreach (var dir in new[] { _src, _dst })
        {
            try { Directory.Delete(dir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void 复制整棵目录树保留相对结构()
    {
        Directory.CreateDirectory(Path.Combine(_src, "data"));
        Directory.CreateDirectory(Path.Combine(_src, "backups", "子目录"));
        File.WriteAllText(Path.Combine(_src, "data", "vault.db"), "db");
        File.WriteAllText(Path.Combine(_src, "backups", "a.pvb"), "backup");
        File.WriteAllText(Path.Combine(_src, "backups", "子目录", "中文 名.txt"), "utf8");

        var (copied, skipped) = DataRootMover.CopyTree(_src, _dst);

        Assert.Equal(3, copied);
        Assert.Equal(0, skipped);
        Assert.Equal("db", File.ReadAllText(Path.Combine(_dst, "data", "vault.db")));
        Assert.Equal("utf8", File.ReadAllText(Path.Combine(_dst, "backups", "子目录", "中文 名.txt")));
    }

    [Fact]
    public void 注册表引导读写往返并恢复原值()
    {
        var original = DataRootMover.GetConfiguredRoot();
        try
        {
            DataRootMover.SetConfiguredRoot(@"D:\测试盘");
            Assert.Equal(@"D:\测试盘", DataRootMover.GetConfiguredRoot());

            DataRootMover.SetConfiguredRoot(null);
            Assert.Null(DataRootMover.GetConfiguredRoot());
        }
        finally
        {
            DataRootMover.SetConfiguredRoot(original);
        }
    }
}
