using System.Text;
using PasswordVault.Core.Exceptions;
using PasswordVault.Core.Models;
using PasswordVault.Core.Security;
using PasswordVault.Infrastructure.Database;
using PasswordVault.Infrastructure.KeyManagement;
using PasswordVault.Infrastructure.Repositories;

namespace PasswordVault.Security.Tests;

/// <summary>
/// 保险库生命周期安全测试（规格书 13 安全验收标准中属于阶段 2 的项目）。
/// 使用低参数 KDF 加速，算法行为与生产参数一致。
/// </summary>
public sealed class VaultManagerTests : IDisposable
{
    private const string MasterPassword = "Sup3r-Secret-主密码-2026!";

    private static readonly KdfParameters FastKdf = new()
    {
        MemoryKiB = 1024,
        Iterations = 2,
        Parallelism = 1,
        HashLength = 32,
    };

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pv-vault-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteConnectionFactory _factory;

    public VaultManagerTests()
    {
        Directory.CreateDirectory(_dir);
        _factory = new SqliteConnectionFactory(Path.Combine(_dir, "vault.db"));
        new DatabaseMigrator(_factory).MigrateAsync().GetAwaiter().GetResult();
    }

    private VaultManager CreateVault(KdfParameters? kdf = null) =>
        new(new VaultConfigRepository(_factory), kdf ?? FastKdf);

    [Fact]
    public async Task 新数据库状态为未初始化()
    {
        var vault = CreateVault();
        await vault.RefreshStateAsync();

        Assert.Equal(VaultState.NotInitialized, vault.State);
    }

    [Fact]
    public async Task 初始化后进入解锁状态且配置版本为1()
    {
        var vault = CreateVault();
        await vault.InitializeAsync(MasterPassword);

        Assert.Equal(VaultState.Unlocked, vault.State);
        var config = await new VaultConfigRepository(_factory).GetAsync();
        Assert.NotNull(config);
        Assert.Equal(1, config.KeyVersion);
        Assert.Equal("Argon2id", config.KdfAlgorithm);
        Assert.Equal(32, config.Salt.Length);
    }

    [Fact]
    public async Task 初始化后数据库文件不含主密码明文()
    {
        var vault = CreateVault();
        await vault.InitializeAsync(MasterPassword);

        Assert.False(DatabaseContains(MasterPassword));
    }

    [Fact]
    public async Task 重复初始化被拒绝()
    {
        var vault = CreateVault();
        await vault.InitializeAsync(MasterPassword);

        await Assert.ThrowsAsync<VaultAlreadyInitializedException>(
            () => vault.InitializeAsync("Another-Master-9!"));
    }

    [Fact]
    public async Task 弱密码初始化被拒绝且不写入配置()
    {
        var vault = CreateVault();

        await Assert.ThrowsAsync<WeakMasterPasswordException>(() => vault.InitializeAsync("short"));

        Assert.Null(await new VaultConfigRepository(_factory).GetAsync());
    }

    [Fact]
    public async Task 正确主密码解锁后DEK与初始化时一致()
    {
        var vault = CreateVault();
        await vault.InitializeAsync(MasterPassword);

        byte[] dekAtInit;
        using (var key = vault.AcquireKey())
        {
            dekAtInit = (byte[])key.Key.Clone();
        }

        vault.Lock();
        await vault.UnlockAsync(MasterPassword);

        using var keyAgain = vault.AcquireKey();
        Assert.Equal(dekAtInit, keyAgain.Key);
    }

    [Fact]
    public async Task 错误主密码解锁失败且保持锁定()
    {
        var vault = CreateVault();
        await vault.InitializeAsync(MasterPassword);
        vault.Lock();

        await Assert.ThrowsAsync<IncorrectMasterPasswordException>(
            () => vault.UnlockAsync("Wrong-Master-123!"));

        Assert.Equal(VaultState.Locked, vault.State);
        Assert.Throws<VaultLockedException>(() => vault.AcquireKey());
    }

    [Fact]
    public async Task 锁定后禁止读取密钥()
    {
        var vault = CreateVault();
        await vault.InitializeAsync(MasterPassword);
        vault.Lock();

        Assert.Equal(VaultState.Locked, vault.State);
        Assert.Throws<VaultLockedException>(() => vault.AcquireKey());
    }

    [Fact]
    public async Task 修改主密码后旧密码失效新密码有效且DEK不变()
    {
        var vault = CreateVault();
        await vault.InitializeAsync("Old-Master-1!");

        byte[] dekBefore;
        using (var key = vault.AcquireKey())
        {
            dekBefore = (byte[])key.Key.Clone();
        }

        await vault.ChangeMasterPasswordAsync("Old-Master-1!", "New-Master-2!");

        var config = await new VaultConfigRepository(_factory).GetAsync();
        Assert.Equal(2, config!.KeyVersion);

        using (var key = vault.AcquireKey())
        {
            Assert.Equal(dekBefore, key.Key); // DEK 不变，无需重加密记录
        }

        var other = CreateVault();
        await Assert.ThrowsAsync<IncorrectMasterPasswordException>(
            () => other.UnlockAsync("Old-Master-1!"));
        await other.UnlockAsync("New-Master-2!");
    }

    [Fact]
    public async Task 修改主密码时旧密码错误则配置不变()
    {
        var vault = CreateVault();
        await vault.InitializeAsync(MasterPassword);

        await Assert.ThrowsAsync<IncorrectMasterPasswordException>(
            () => vault.ChangeMasterPasswordAsync("Wrong-Old-1!", "New-Master-2!"));

        var config = await new VaultConfigRepository(_factory).GetAsync();
        Assert.Equal(1, config!.KeyVersion);
    }

    [Fact]
    public async Task 篡改封装DEK后正确主密码也无法解锁()
    {
        var vault = CreateVault();
        await vault.InitializeAsync(MasterPassword);

        var repo = new VaultConfigRepository(_factory);
        var config = await repo.GetAsync() ?? throw new InvalidOperationException("配置应存在");
        var tampered = (byte[])config.WrappedDek.Clone();
        tampered[0] ^= 0xFF;

        await using (var connection = await _factory.OpenAsync())
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "UPDATE vault_config SET wrapped_dek = $d WHERE id = 1;";
            command.Parameters.AddWithValue("$d", tampered);
            await command.ExecuteNonQueryAsync();
        }

        var reopened = CreateVault();
        await Assert.ThrowsAsync<IncorrectMasterPasswordException>(
            () => reopened.UnlockAsync(MasterPassword));
    }

    [Fact]
    public async Task 解锁使用数据库中记录的KDF参数而非构造默认值()
    {
        // 用低参数初始化，再用默认生产参数的实例解锁：证明参数来自 vault_config
        var vault = CreateVault();
        await vault.InitializeAsync(MasterPassword);
        vault.Lock();

        var productionVault = new VaultManager(new VaultConfigRepository(_factory));
        await productionVault.UnlockAsync(MasterPassword);

        Assert.Equal(VaultState.Unlocked, productionVault.State);
    }

    private bool DatabaseContains(string text)
    {
        var needle = Encoding.UTF8.GetBytes(text);
        foreach (var file in Directory.GetFiles(_dir, "vault.db*"))
        {
            // SQLite 连接池可能仍持有句柄，必须用共享方式打开
            using var stream = new FileStream(
                file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            if (bytes.AsSpan().IndexOf(needle) >= 0)
            {
                return true;
            }
        }

        return false;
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
