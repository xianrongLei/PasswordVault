using Dapper;
using PasswordVault.Infrastructure.Database;
using PasswordVault.Infrastructure.Database.Entities;

namespace PasswordVault.Infrastructure.Repositories;

/// <summary>passwords 表数据访问（Dapper）。只存取密文行，不做任何加解密。</summary>
public sealed class PasswordRepository(SqliteConnectionFactory factory)
{
    public async Task<bool> InsertAsync(PasswordEntity entity, CancellationToken ct = default)
    {
        await using var connection = await factory.OpenAsync(ct).ConfigureAwait(false);
        var inserted = await connection.ExecuteAsync(
            """
            INSERT INTO passwords (id, encrypted_data, nonce, auth_tag, created_at, updated_at)
            VALUES (@Id, @EncryptedData, @Nonce, @AuthTag, @CreatedAt, @UpdatedAt);
            """,
            entity).ConfigureAwait(false);
        return inserted == 1;
    }

    /// <summary>批量插入，单事务：任何一条失败则整批回滚（导入/恢复要求，规格书 7.8）。</summary>
    public async Task<int> InsertManyAsync(
        IReadOnlyList<PasswordEntity> entities, CancellationToken ct = default)
    {
        if (entities.Count == 0)
        {
            return 0;
        }

        await using var connection = await factory.OpenAsync(ct).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        try
        {
            var total = 0;
            foreach (var entity in entities)
            {
                total += await connection.ExecuteAsync(
                    new CommandDefinition(
                        """
                        INSERT INTO passwords (id, encrypted_data, nonce, auth_tag, created_at, updated_at)
                        VALUES (@Id, @EncryptedData, @Nonce, @AuthTag, @CreatedAt, @UpdatedAt);
                        """,
                        entity,
                        transaction: (Microsoft.Data.Sqlite.SqliteTransaction)transaction,
                        cancellationToken: ct)).ConfigureAwait(false);
            }

            await transaction.CommitAsync(ct).ConfigureAwait(false);
            return total;
        }
        catch
        {
            await transaction.RollbackAsync(ct).ConfigureAwait(false);
            throw;
        }
    }

    public async Task<bool> UpdateAsync(PasswordEntity entity, CancellationToken ct = default)
    {
        await using var connection = await factory.OpenAsync(ct).ConfigureAwait(false);
        var updated = await connection.ExecuteAsync(
            """
            UPDATE passwords
            SET encrypted_data = @EncryptedData,
                nonce = @Nonce,
                auth_tag = @AuthTag,
                updated_at = @UpdatedAt
            WHERE id = @Id;
            """,
            entity).ConfigureAwait(false);
        return updated == 1;
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await factory.OpenAsync(ct).ConfigureAwait(false);
        var deleted = await connection.ExecuteAsync(
            "DELETE FROM passwords WHERE id = @id;", new { id }).ConfigureAwait(false);
        return deleted == 1;
    }

    /// <summary>批量删除：单事务，要么全删要么不删。</summary>
    public async Task<int> DeleteManyAsync(IReadOnlyCollection<string> ids, CancellationToken ct = default)
    {
        if (ids.Count == 0)
        {
            return 0;
        }

        await using var connection = await factory.OpenAsync(ct).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);
        var total = 0;
        foreach (var id in ids)
        {
            total += await connection.ExecuteAsync(new CommandDefinition(
                "DELETE FROM passwords WHERE id = @id;",
                new { id },
                transaction: transaction,
                cancellationToken: ct)).ConfigureAwait(false);
        }

        await transaction.CommitAsync(ct).ConfigureAwait(false);
        return total;
    }

    public async Task<int> DeleteAllAsync(CancellationToken ct = default)
    {
        await using var connection = await factory.OpenAsync(ct).ConfigureAwait(false);
        return await connection.ExecuteAsync("DELETE FROM passwords;").ConfigureAwait(false);
    }

    public async Task<PasswordEntity?> GetByIdAsync(string id, CancellationToken ct = default)
    {
        await using var connection = await factory.OpenAsync(ct).ConfigureAwait(false);
        return await connection.QuerySingleOrDefaultAsync<PasswordEntity>(
            new CommandDefinition(
                "SELECT id AS Id, encrypted_data AS EncryptedData, nonce AS Nonce, auth_tag AS AuthTag, created_at AS CreatedAt, updated_at AS UpdatedAt FROM passwords WHERE id = @id;",
                new { id },
                cancellationToken: ct)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PasswordEntity>> GetAllAsync(CancellationToken ct = default)
    {
        await using var connection = await factory.OpenAsync(ct).ConfigureAwait(false);
        var rows = await connection.QueryAsync<PasswordEntity>(
            new CommandDefinition(
                """
                SELECT id AS Id, encrypted_data AS EncryptedData, nonce AS Nonce, auth_tag AS AuthTag, created_at AS CreatedAt, updated_at AS UpdatedAt
                FROM passwords
                ORDER BY updated_at DESC;
                """,
                cancellationToken: ct)).ConfigureAwait(false);
        return rows.AsList();
    }

    public async Task<HashSet<string>> GetAllIdsAsync(CancellationToken ct = default)
    {
        await using var connection = await factory.OpenAsync(ct).ConfigureAwait(false);
        var ids = await connection.QueryAsync<string>(
            new CommandDefinition("SELECT id FROM passwords;", cancellationToken: ct))
            .ConfigureAwait(false);
        return [.. ids];
    }

    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        await using var connection = await factory.OpenAsync(ct).ConfigureAwait(false);
        return await connection.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM passwords;").ConfigureAwait(false);
    }
}
