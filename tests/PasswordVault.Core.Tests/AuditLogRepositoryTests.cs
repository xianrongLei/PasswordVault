using Dapper;
using PasswordVault.Infrastructure.Database;
using PasswordVault.Infrastructure.Repositories;

namespace PasswordVault.Core.Tests;

public class AuditLogRepositoryTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "pv-audit-" + Guid.NewGuid().ToString("N"));
    private readonly SqliteConnectionFactory _factory;

    public AuditLogRepositoryTests()
    {
        Directory.CreateDirectory(_dir);
        _factory = new SqliteConnectionFactory(Path.Combine(_dir, "vault.db"));
        new DatabaseMigrator(_factory).MigrateAsync().GetAwaiter().GetResult();
    }

    [Fact]
    public async Task 插入审计记录后可查询()
    {
        var repository = new AuditLogRepository(_factory);
        await repository.InsertAsync("gui", "vault.unlock", null, "success");
        await repository.InsertAsync("api:hermes", "secret.reveal", "uuid-001", "success");

        await using var connection = await _factory.OpenAsync();
        var count = await connection.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM audit_logs;");

        Assert.Equal(2, count);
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
