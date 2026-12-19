using Microsoft.Data.Sqlite;

namespace PasswordVault.Infrastructure.Database;

/// <summary>
/// 统一数据库连接工厂（规格书 4.5）：所有组件从这里取连接，
/// 打开时统一应用 PRAGMA（WAL / synchronous=FULL / busy_timeout=5000，外键由连接串启用）。
/// 不允许各组件自行维护独立连接池。
/// </summary>
public sealed class SqliteConnectionFactory
{
    private readonly string _connectionString;

    public SqliteConnectionFactory(string databasePath)
    {
        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
        };
        _connectionString = builder.ToString();
    }

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText =
            "PRAGMA journal_mode=WAL; PRAGMA synchronous=FULL; PRAGMA busy_timeout=5000;";
        await command.ExecuteNonQueryAsync(cancellationToken);

        return connection;
    }
}
