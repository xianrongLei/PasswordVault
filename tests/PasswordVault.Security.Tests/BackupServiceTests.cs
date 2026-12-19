using PasswordVault.Core.Exceptions;
using PasswordVault.Core.Interfaces;

namespace PasswordVault.Security.Tests;

/// <summary>.pvb 加密备份与恢复（规格书 7.7）。</summary>
public sealed class BackupServiceTests : ServiceTestBase
{
    private const string BackupPassword = "Backup-备份-Pass!2026";

    private string BackupPath() => Path.Combine(Dir, "test-" + Guid.NewGuid().ToString("N") + ".pvb");

    [Fact]
    public async Task 备份后清空再恢复_记录完整还原()
    {
        var a = await Service.CreateAsync(NewRecord("网银", "网银-密码-123", userName: "张三"));
        var b = await Service.CreateAsync(NewRecord("邮箱", "邮箱-密码-456", tags: ["重要"]));
        var c = await Service.CreateAsync(NewRecord("路由器", "路由-密码-789"));

        var file = BackupPath();
        var backup = await Backup.CreateBackupAsync(file, BackupPassword);
        Assert.Equal(3, backup.RecordCount);

        foreach (var id in new[] { a.Id, b.Id, c.Id })
        {
            await Service.DeleteAsync(id);
        }

        Assert.Equal(0, await Service.CountAsync());

        var restore = await Backup.RestoreBackupAsync(file, BackupPassword, RestoreMode.MergeSkipExisting);

        Assert.Equal(3, restore.Imported);
        Assert.Equal(0, restore.Skipped);
        Assert.Equal("网银-密码-123", (await Service.GetAsync(a.Id)).Password);
        Assert.Equal("张三", (await Service.GetAsync(a.Id)).UserName);
        Assert.Equal(["重要"], (await Service.GetAsync(b.Id)).Tags);
        Assert.Equal("路由-密码-789", (await Service.GetAsync(c.Id)).Password);
    }

    [Fact]
    public async Task 备份文件不含记录明文()
    {
        await Service.CreateAsync(NewRecord("绝密标题-NOPE", "绝密密码-NOPE-123"));

        var file = BackupPath();
        await Backup.CreateBackupAsync(file, BackupPassword);

        var bytes = await File.ReadAllBytesAsync(file);
        Assert.True(bytes.AsSpan().IndexOf("绝密密码-NOPE-123"u8) < 0);
        Assert.True(bytes.AsSpan().IndexOf("绝密标题-NOPE"u8) < 0);
    }

    [Fact]
    public async Task 备份口令错误无法解开()
    {
        await Service.CreateAsync(NewRecord("A", "密码A-12345678"));
        var file = BackupPath();
        await Backup.CreateBackupAsync(file, BackupPassword);

        await Assert.ThrowsAsync<IncorrectMasterPasswordException>(
            () => Backup.RestoreBackupAsync(file, "错误的备份口令-999", RestoreMode.MergeSkipExisting));
    }

    [Fact]
    public async Task 备份文件被篡改会被认证发现()
    {
        await Service.CreateAsync(NewRecord("A", "密码A-12345678"));
        var file = BackupPath();
        await Backup.CreateBackupAsync(file, BackupPassword);

        var bytes = await File.ReadAllBytesAsync(file);
        bytes[^10] ^= 0xFF; // 翻转 Payload 密文一个比特
        await File.WriteAllBytesAsync(file, bytes);

        await Assert.ThrowsAsync<VaultCorruptedException>(
            () => Backup.RestoreBackupAsync(file, BackupPassword, RestoreMode.MergeSkipExisting));
    }

    [Fact]
    public async Task 弱备份口令被策略拒绝()
    {
        await Assert.ThrowsAsync<WeakMasterPasswordException>(
            () => Backup.CreateBackupAsync(BackupPath(), "12345678"));
    }

    [Fact]
    public async Task 合并模式跳过已存在记录()
    {
        await Service.CreateAsync(NewRecord("已存在", "密码A-12345678"));
        var file = BackupPath();
        await Backup.CreateBackupAsync(file, BackupPassword);

        var restore = await Backup.RestoreBackupAsync(file, BackupPassword, RestoreMode.MergeSkipExisting);

        Assert.Equal(0, restore.Imported);
        Assert.Equal(1, restore.Skipped);
        Assert.Equal(1, await Service.CountAsync());
    }

    [Fact]
    public async Task 替换模式清空后只保留备份内容()
    {
        await Service.CreateAsync(NewRecord("备份内", "密码A-12345678"));
        var file = BackupPath();
        await Backup.CreateBackupAsync(file, BackupPassword);

        await Service.CreateAsync(NewRecord("备份后新增", "密码B-12345678"));
        Assert.Equal(2, await Service.CountAsync());

        var restore = await Backup.RestoreBackupAsync(file, BackupPassword, RestoreMode.ReplaceAll);

        Assert.Equal(1, restore.Imported);
        Assert.Equal(1, await Service.CountAsync());
        Assert.Single(await Service.ListAsync(search: "备份内"));
        Assert.Empty(await Service.ListAsync(search: "备份后新增"));
    }

    [Fact]
    public async Task 锁定状态不能备份或恢复()
    {
        Vault.Lock();

        await Assert.ThrowsAsync<VaultLockedException>(
            () => Backup.CreateBackupAsync(BackupPath(), BackupPassword));
        await Assert.ThrowsAsync<VaultLockedException>(
            () => Backup.RestoreBackupAsync("x", BackupPassword, RestoreMode.MergeSkipExisting));
    }

    [Fact]
    public async Task 非备份文件头被识别拒绝()
    {
        var file = BackupPath();
        await File.WriteAllTextAsync(file, "这不是备份文件");

        await Assert.ThrowsAsync<VaultCorruptedException>(
            () => Backup.RestoreBackupAsync(file, BackupPassword, RestoreMode.MergeSkipExisting));
    }
}
