using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Dapper;
using PasswordVault.Core.Interfaces;
using PasswordVault.Infrastructure.Database;

namespace PasswordVault.Infrastructure.Services;

/// <summary>
/// api_tokens 表操作（规格书 4.3/8.7）：Token 明文为 256 bit CSPRNG 的 base64url；
/// 数据库只存 SHA-256 哈希；验证走哈希查询 + FixedTimeEquals 双重确认。
/// </summary>
public sealed class ApiTokenService(SqliteConnectionFactory factory) : IApiTokenService
{
    private const long LastUsedRefreshSeconds = 60;

    public async Task<(ApiTokenInfo Info, string PlainToken)> CreateAsync(
        string name,
        IReadOnlyList<string> scopes,
        long? expiresAtUnixSeconds,
        CancellationToken cancellationToken = default)
    {
        name = name.Trim();
        if (name.Length == 0)
        {
            throw new ArgumentException("Token 名称不能为空", nameof(name));
        }

        var scopeList = scopes.Distinct().ToList();
        if (scopeList.Count == 0 || scopeList.Any(s => !ApiScopes.All.Contains(s)))
        {
            throw new ArgumentException("权限列表为空或包含未知权限", nameof(scopes));
        }

        var plain = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(plain));
        var id = Guid.NewGuid().ToString("N");
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        const string sql =
            "INSERT INTO api_tokens (id, name, token_hash, scopes, created_at, expires_at, revoked) " +
            "VALUES ($id, $name, $hash, $scopes, $createdAt, $expiresAt, 0);";

        await using var connection = await factory.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            sql,
            new
            {
                id,
                name,
                hash,
                scopes = JsonSerializer.Serialize(scopeList),
                createdAt = now,
                expiresAt = expiresAtUnixSeconds,
            },
            cancellationToken: cancellationToken));

        return (new ApiTokenInfo(id, name, scopeList, now, null, expiresAtUnixSeconds, false), plain);
    }

    public async Task<bool> RevokeAsync(string id, CancellationToken cancellationToken = default)
    {
        const string sql = "UPDATE api_tokens SET revoked = 1 WHERE id = $id;";
        await using var connection = await factory.OpenAsync(cancellationToken);
        var rows = await connection.ExecuteAsync(
            new CommandDefinition(sql, new { id }, cancellationToken: cancellationToken));
        return rows > 0;
    }

    public async Task<IReadOnlyList<ApiTokenInfo>> ListAsync(CancellationToken cancellationToken = default)
    {
        const string sql =
            "SELECT id AS Id, name AS Name, scopes AS Scopes, created_at AS CreatedAt, " +
            "last_used_at AS LastUsedAt, expires_at AS ExpiresAt, revoked AS Revoked " +
            "FROM api_tokens ORDER BY created_at DESC;";

        await using var connection = await factory.OpenAsync(cancellationToken);
        var rows = await connection.QueryAsync<TokenRow>(
            new CommandDefinition(sql, cancellationToken: cancellationToken));

        return rows.Select(r => new ApiTokenInfo(
            r.Id,
            r.Name,
            ParseScopes(r.Scopes),
            r.CreatedAt,
            r.LastUsedAt,
            r.ExpiresAt,
            r.Revoked != 0)).ToList();
    }

    public async Task<ApiTokenPrincipal?> ValidateAsync(
        string plainToken,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(plainToken))
        {
            return null;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(plainToken));

        const string sql =
            "SELECT id AS Id, name AS Name, token_hash AS TokenHash, scopes AS Scopes, " +
            "created_at AS CreatedAt, last_used_at AS LastUsedAt, expires_at AS ExpiresAt, revoked AS Revoked " +
            "FROM api_tokens WHERE token_hash = $hash;";

        await using var connection = await factory.OpenAsync(cancellationToken);
        var row = await connection.QueryFirstOrDefaultAsync<TokenRow>(
            new CommandDefinition(sql, new { hash }, cancellationToken: cancellationToken));

        if (row is null ||
            !CryptographicOperations.FixedTimeEquals(row.TokenHash, hash) ||
            row.Revoked != 0 ||
            (row.ExpiresAt is long e && e < DateTimeOffset.UtcNow.ToUnixTimeSeconds()))
        {
            return null;
        }

        // last_used_at 最多每分钟回写一次，避免高频轮询放大数据库写入
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (row.LastUsedAt is null or < 1 || now - row.LastUsedAt >= LastUsedRefreshSeconds)
        {
            const string touch =
                "UPDATE api_tokens SET last_used_at = $now WHERE id = $id " +
                "AND (last_used_at IS NULL OR last_used_at < $threshold);";
            await connection.ExecuteAsync(new CommandDefinition(
                touch,
                new { now, threshold = now - LastUsedRefreshSeconds, id = row.Id },
                cancellationToken: cancellationToken));
        }

        return new ApiTokenPrincipal(row.Id, row.Name, ParseScopes(row.Scopes));
    }

    private static IReadOnlyList<string> ParseScopes(string json) =>
        JsonSerializer.Deserialize<List<string>>(json) ?? [];

    private sealed class TokenRow
    {
        public required string Id { get; set; }
        public required string Name { get; set; }
        public required byte[] TokenHash { get; set; }
        public required string Scopes { get; set; }
        public long CreatedAt { get; set; }
        public long? LastUsedAt { get; set; }
        public long? ExpiresAt { get; set; }
        public long Revoked { get; set; }
    }
}
