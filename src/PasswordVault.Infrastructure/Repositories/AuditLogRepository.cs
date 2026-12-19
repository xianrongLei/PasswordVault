using Dapper;
using PasswordVault.Infrastructure.Database;

namespace PasswordVault.Infrastructure.Repositories;

/// <summary>
/// 审计日志写入。禁止记录密码、主密码、Token 明文、AES 密钥（规格书 4.4）。
/// </summary>
public interface IAuditLogRepository
{
    Task InsertAsync(
        string actor,
        string action,
        string? recordId,
        string result,
        CancellationToken cancellationToken = default);
}

public sealed class AuditLogRepository(SqliteConnectionFactory factory) : IAuditLogRepository
{
    public async Task InsertAsync(
        string actor,
        string action,
        string? recordId,
        string result,
        CancellationToken cancellationToken = default)
    {
        const string sql =
            "INSERT INTO audit_logs (actor, action, record_id, timestamp, result) " +
            "VALUES ($actor, $action, $recordId, $timestamp, $result);";

        await using var connection = await factory.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                actor,
                action,
                recordId,
                timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                result,
            },
            cancellationToken: cancellationToken));
    }
}
