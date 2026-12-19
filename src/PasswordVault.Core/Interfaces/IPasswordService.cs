using PasswordVault.Core.Models;

namespace PasswordVault.Core.Interfaces;

/// <summary>
/// 密码记录业务服务（规格书 6.1）。GUI 与 HTTP API 共用；
/// 所有方法要求保险库处于解锁状态，否则抛 VaultLockedException。
/// 列表/搜索走内存索引（解锁后构建），不逐条解密；
/// 仅 GetAsync 解密单条完整记录。
/// </summary>
public interface IPasswordService
{
    /// <summary>列出/搜索记录元数据。search 为空时列出全部。</summary>
    Task<IReadOnlyList<RecordMetadata>> ListAsync(
        string? search = null,
        string? category = null,
        string? tag = null,
        bool favoritesOnly = false,
        CancellationToken ct = default);

    /// <summary>获取单条完整记录（含密码，触发单条解密）。</summary>
    Task<PasswordRecord> GetAsync(string id, CancellationToken ct = default);

    Task<PasswordRecord> CreateAsync(PasswordRecord record, CancellationToken ct = default);

    Task<PasswordRecord> UpdateAsync(PasswordRecord record, CancellationToken ct = default);

    Task<bool> DeleteAsync(string id, CancellationToken ct = default);

    /// <summary>批量删除（单事务原子执行）；返回实际删除条数。</summary>
    Task<int> DeleteManyAsync(IReadOnlyCollection<string> ids, CancellationToken ct = default);

    Task<bool> ToggleFavoriteAsync(string id, CancellationToken ct = default);

    Task<IReadOnlyList<string>> ListCategoriesAsync(CancellationToken ct = default);

    Task<IReadOnlyList<string>> ListTagsAsync(CancellationToken ct = default);

    Task<int> CountAsync(CancellationToken ct = default);
}
