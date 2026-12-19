using Microsoft.Data.Sqlite;

namespace PasswordVault.Infrastructure.Database;

/// <summary>
/// 版本化数据库迁移（规格书 4.5）：schema_migrations 记录已应用版本，
/// 未应用脚本按版本号顺序在事务中执行，失败回滚。
/// 新增迁移 = 向 Migrations 数组末尾追加新版本号，禁止修改已发布脚本。
/// </summary>
public sealed class DatabaseMigrator
{
    public sealed record Migration(int Version, string Name, string Sql);

    public const int CurrentVersion = 1;

    private readonly SqliteConnectionFactory _factory;

    private static readonly Migration[] Migrations =
    [
        new(1, "initial", """
            CREATE TABLE passwords (
                id TEXT PRIMARY KEY,
                encrypted_data BLOB NOT NULL,
                nonce BLOB NOT NULL,
                auth_tag BLOB NOT NULL,
                created_at INTEGER NOT NULL,
                updated_at INTEGER NOT NULL
            );

            CREATE TABLE vault_config (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                salt BLOB NOT NULL,
                kdf_algorithm TEXT NOT NULL,
                kdf_parameters TEXT NOT NULL,
                wrapped_dek BLOB NOT NULL,
                dek_nonce BLOB NOT NULL,
                dek_tag BLOB NOT NULL,
                key_version INTEGER NOT NULL,
                created_at INTEGER NOT NULL
            );

            CREATE TABLE api_tokens (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                token_hash BLOB NOT NULL,
                scopes TEXT NOT NULL,
                created_at INTEGER NOT NULL,
                last_used_at INTEGER,
                expires_at INTEGER,
                revoked INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE audit_logs (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                actor TEXT NOT NULL,
                action TEXT NOT NULL,
                record_id TEXT,
                timestamp INTEGER NOT NULL,
                result TEXT NOT NULL
            );

            CREATE INDEX idx_audit_logs_timestamp ON audit_logs(timestamp);
            """),
    ];

    public DatabaseMigrator(SqliteConnectionFactory factory) => _factory = factory;

    /// <summary>执行所有未应用的迁移，返回本次应用的版本号列表。</summary>
    public async Task<IReadOnlyList<int>> MigrateAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await _factory.OpenAsync(cancellationToken);

        await using (var ensure = connection.CreateCommand())
        {
            ensure.CommandText =
                "CREATE TABLE IF NOT EXISTS schema_migrations (" +
                "version INTEGER PRIMARY KEY, name TEXT NOT NULL, applied_at INTEGER NOT NULL);";
            await ensure.ExecuteNonQueryAsync(cancellationToken);
        }

        var applied = new HashSet<int>();
        await using (var read = connection.CreateCommand())
        {
            read.CommandText = "SELECT version FROM schema_migrations ORDER BY version;";
            await using var reader = await read.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                applied.Add(reader.GetInt32(0));
            }
        }

        var justApplied = new List<int>();
        foreach (var migration in Migrations.Where(m => !applied.Contains(m.Version)))
        {
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
            try
            {
                await using (var exec = connection.CreateCommand())
                {
                    exec.Transaction = transaction;
                    exec.CommandText = migration.Sql;
                    await exec.ExecuteNonQueryAsync(cancellationToken);
                }

                await using (var record = connection.CreateCommand())
                {
                    record.Transaction = transaction;
                    record.CommandText =
                        "INSERT INTO schema_migrations (version, name, applied_at) VALUES ($v, $n, $t);";
                    record.Parameters.AddWithValue("$v", migration.Version);
                    record.Parameters.AddWithValue("$n", migration.Name);
                    record.Parameters.AddWithValue("$t", DateTimeOffset.UtcNow.ToUnixTimeSeconds());
                    await record.ExecuteNonQueryAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                justApplied.Add(migration.Version);
            }
            catch
            {
                await transaction.RollbackAsync(cancellationToken);
                throw;
            }
        }

        return justApplied;
    }
}
