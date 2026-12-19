using Dapper;
using PasswordVault.Infrastructure.Database;
using PasswordVault.Infrastructure.Database.Entities;

namespace PasswordVault.Infrastructure.Repositories;

/// <summary>vault_config 单行配置表访问（唯一允许直接操作该表的组件）。</summary>
public interface IVaultConfigRepository
{
    Task<VaultConfigEntity?> GetAsync(CancellationToken cancellationToken = default);

    Task InsertAsync(VaultConfigEntity config, CancellationToken cancellationToken = default);

    /// <summary>
    /// 密钥轮换更新：仅当 key_version 仍为 expectedVersion 时成功（乐观并发，规格书 12.4）。
    /// </summary>
    Task<bool> UpdateRekeyAsync(
        VaultConfigEntity config,
        long expectedVersion,
        CancellationToken cancellationToken = default);
}

public sealed class VaultConfigRepository(SqliteConnectionFactory factory) : IVaultConfigRepository
{
    private const string SelectSql =
        "SELECT id AS Id, salt AS Salt, kdf_algorithm AS KdfAlgorithm, kdf_parameters AS KdfParameters, " +
        "wrapped_dek AS WrappedDek, dek_nonce AS DekNonce, dek_tag AS DekTag, " +
        "key_version AS KeyVersion, created_at AS CreatedAt " +
        "FROM vault_config WHERE id = 1;";

    public async Task<VaultConfigEntity?> GetAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await factory.OpenAsync(cancellationToken);
        return await connection.QueryFirstOrDefaultAsync<VaultConfigEntity>(
            new CommandDefinition(SelectSql, cancellationToken: cancellationToken));
    }

    public async Task InsertAsync(VaultConfigEntity config, CancellationToken cancellationToken = default)
    {
        const string sql =
            "INSERT INTO vault_config (id, salt, kdf_algorithm, kdf_parameters, wrapped_dek, dek_nonce, dek_tag, key_version, created_at) " +
            "VALUES (1, $salt, $algorithm, $parameters, $wrapped, $nonce, $tag, $version, $createdAt);";

        await using var connection = await factory.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                salt = config.Salt,
                algorithm = config.KdfAlgorithm,
                parameters = config.KdfParameters,
                wrapped = config.WrappedDek,
                nonce = config.DekNonce,
                tag = config.DekTag,
                version = config.KeyVersion,
                createdAt = config.CreatedAt,
            },
            cancellationToken: cancellationToken));
    }

    public async Task<bool> UpdateRekeyAsync(
        VaultConfigEntity config,
        long expectedVersion,
        CancellationToken cancellationToken = default)
    {
        const string sql =
            "UPDATE vault_config SET salt = $salt, kdf_algorithm = $algorithm, kdf_parameters = $parameters, " +
            "wrapped_dek = $wrapped, dek_nonce = $nonce, dek_tag = $tag, key_version = $newVersion " +
            "WHERE id = 1 AND key_version = $expectedVersion;";

        await using var connection = await factory.OpenAsync(cancellationToken);
        var rows = await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                salt = config.Salt,
                algorithm = config.KdfAlgorithm,
                parameters = config.KdfParameters,
                wrapped = config.WrappedDek,
                nonce = config.DekNonce,
                tag = config.DekTag,
                newVersion = config.KeyVersion,
                expectedVersion,
            },
            cancellationToken: cancellationToken));

        return rows == 1;
    }
}
