using PasswordVault.Infrastructure.Database;

namespace PasswordVault.Core.Tests;

public class DatabaseMigratorTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "pv-mig-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteConnectionFactory _factory;

    public DatabaseMigratorTests()
    {
        Directory.CreateDirectory(_dir);
        _factory = new SqliteConnectionFactory(Path.Combine(_dir, "vault.db"));
    }

    [Fact]
    public async Task 首次迁移创建全部业务表()
    {
        var applied = await new DatabaseMigrator(_factory).MigrateAsync();

        Assert.Equal([DatabaseMigrator.CurrentVersion], applied);

        await using var connection = await _factory.OpenAsync();
        foreach (var table in new[] { "passwords", "vault_config", "api_tokens", "audit_logs", "schema_migrations" })
        {
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT COUNT(*) FROM {table};";
            var count = await command.ExecuteScalarAsync();
            Assert.NotNull(count); // 表存在（计数为 0）
        }
    }

    [Fact]
    public async Task 重复迁移幂等()
    {
        var migrator = new DatabaseMigrator(_factory);
        await migrator.MigrateAsync();
        var second = await migrator.MigrateAsync();

        Assert.Empty(second);

        await using var connection = await _factory.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM schema_migrations;";
        Assert.Equal(1L, Convert.ToInt64(await command.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task 连接工厂应用PRAGMA配置()
    {
        await using var connection = await _factory.OpenAsync();

        await using (var journal = connection.CreateCommand())
        {
            journal.CommandText = "PRAGMA journal_mode;";
            Assert.Equal("wal", Convert.ToString(await journal.ExecuteScalarAsync()));
        }

        await using (var busy = connection.CreateCommand())
        {
            busy.CommandText = "PRAGMA busy_timeout;";
            Assert.Equal(5000L, Convert.ToInt64(await busy.ExecuteScalarAsync()));
        }

        await using (var foreignKeys = connection.CreateCommand())
        {
            foreignKeys.CommandText = "PRAGMA foreign_keys;";
            Assert.Equal(1L, Convert.ToInt64(await foreignKeys.ExecuteScalarAsync()));
        }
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
