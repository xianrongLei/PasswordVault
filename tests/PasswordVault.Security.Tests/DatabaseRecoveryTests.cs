using System.Text;
using Microsoft.Data.Sqlite;
using PasswordVault.Core.Models;
using PasswordVault.Infrastructure.Database;
using PasswordVault.Infrastructure.KeyManagement;
using PasswordVault.Infrastructure.Repositories;
using PasswordVault.Infrastructure.Services;

namespace PasswordVault.Security.Tests;

/// <summary>
/// 阶段 6：数据库损坏处理与 vault.db 迁移恢复（规格书 11.3、12.1、15）。
/// 程序与数据完全分离：拷走 vault.db + 主密码即可在新目录/新机器完整恢复。
/// </summary>
public sealed class DatabaseRecoveryTests : ServiceTestBase
{
    [Fact]
    public async Task 数据库损坏_垃圾文件_抛出明确异常而非静默通过()
    {
        var corrupt = Path.Combine(Dir, "corrupt.db");
        var garbage = Encoding.ASCII.GetBytes("THIS IS NOT A SQLITE DATABASE FILE - CORRUPTED!!!!");
        await File.WriteAllBytesAsync(corrupt, garbage);

        var factory = new SqliteConnectionFactory(corrupt);
        var ex = await Assert.ThrowsAsync<SqliteException>(
            () => new DatabaseMigrator(factory).MigrateAsync());
        Assert.Contains("database", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task 数据库迁移_拷贝vaultdb到新目录_仍可解锁并读取记录()
    {
        var created = await Service.CreateAsync(NewRecord(
            "网银账号", "P@ssw0rd-中文-123",
            userName: "张三", category: "银行", tags: ["重要", "个人"]));

        // 释放连接池（关闭时 WAL checkpoint 落盘），再整体拷贝 vault.db
        SqliteConnection.ClearAllPools();
        var newDir = Path.Combine(Dir, "migrated");
        Directory.CreateDirectory(newDir);
        var newDb = Path.Combine(newDir, "vault.db");
        File.Copy(Path.Combine(Dir, "vault.db"), newDb);

        // 模拟“新机器”：全新服务链 + 同一主密码
        var factory2 = new SqliteConnectionFactory(newDb);
        await new DatabaseMigrator(factory2).MigrateAsync();

        var vault2 = new VaultManager(new VaultConfigRepository(factory2), FastKdf);
        await vault2.RefreshStateAsync();
        Assert.Equal(VaultState.Locked, vault2.State);

        await vault2.UnlockAsync(MasterPassword);
        var service2 = new PasswordService(
            vault2, new PasswordRepository(factory2), new AuditLogRepository(factory2));

        var hits = await service2.ListAsync("网银");
        Assert.Single(hits);
        var full = await service2.GetAsync(created.Id);
        Assert.Equal("张三", full.UserName);
        Assert.Equal("P@ssw0rd-中文-123", full.Password);
        Assert.Equal("银行", full.Category);
        Assert.Equal(["重要", "个人"], full.Tags);
    }

    [Fact]
    public async Task 数据库迁移_拷贝后旧主密码错误_无法解密()
    {
        await Service.CreateAsync(NewRecord("邮箱", "s3cret-邮件-pwd"));
        SqliteConnection.ClearAllPools();

        var newDb = Path.Combine(Dir, "copy2.db");
        File.Copy(Path.Combine(Dir, "vault.db"), newDb);

        var factory2 = new SqliteConnectionFactory(newDb);
        await new DatabaseMigrator(factory2).MigrateAsync();
        var vault2 = new VaultManager(new VaultConfigRepository(factory2), FastKdf);
        await vault2.RefreshStateAsync();

        await Assert.ThrowsAsync<PasswordVault.Core.Exceptions.IncorrectMasterPasswordException>(
            () => vault2.UnlockAsync("错误的主密码-A!2345"));
    }
}
