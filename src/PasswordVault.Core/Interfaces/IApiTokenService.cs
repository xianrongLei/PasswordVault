namespace PasswordVault.Core.Interfaces;

/// <summary>API 权限范围（规格书 8.2/8.7）。Agent 默认不含 write/delete/admin。</summary>
public static class ApiScopes
{
    public const string Status = "vault:status";
    public const string Search = "vault:search";
    public const string Read = "vault:read";
    public const string Reveal = "vault:reveal";
    public const string Write = "vault:write";
    public const string Delete = "vault:delete";
    public const string Admin = "vault:admin";

    public static readonly string[] All = [Status, Search, Read, Reveal, Write, Delete, Admin];

    public static readonly string[] AgentDefaults = [Status, Search, Read, Reveal];
}

/// <summary>已通过 Token 认证的调用方身份。</summary>
public sealed record ApiTokenPrincipal(string Id, string Name, IReadOnlyList<string> Scopes)
{
    public bool HasScope(string scope) => Scopes.Contains(scope);
}

/// <summary>Token 管理视图（不含明文与哈希）。</summary>
public sealed record ApiTokenInfo(
    string Id,
    string Name,
    IReadOnlyList<string> Scopes,
    long CreatedAt,
    long? LastUsedAt,
    long? ExpiresAt,
    bool Revoked)
{
    public bool IsExpired(long nowUnixSeconds) => ExpiresAt is long e && e < nowUnixSeconds;
}

/// <summary>
/// Agent Token 生命周期（规格书 8.7 / 4.3）。
/// 数据库只存 SHA-256 哈希；明文只在创建时返回一次；验证使用固定时间比较（8.8-5）。
/// </summary>
public interface IApiTokenService
{
    /// <summary>创建 Token：返回管理视图 + 明文（仅此一次展示机会）。</summary>
    Task<(ApiTokenInfo Info, string PlainToken)> CreateAsync(
        string name,
        IReadOnlyList<string> scopes,
        long? expiresAtUnixSeconds,
        CancellationToken cancellationToken = default);

    Task<bool> RevokeAsync(string id, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ApiTokenInfo>> ListAsync(CancellationToken cancellationToken = default);

    /// <summary>验证 Token 明文；无效/撤销/过期返回 null。成功时刷新 last_used_at。</summary>
    Task<ApiTokenPrincipal?> ValidateAsync(string plainToken, CancellationToken cancellationToken = default);
}
