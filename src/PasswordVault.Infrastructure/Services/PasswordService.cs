using PasswordVault.Core.Exceptions;
using PasswordVault.Core.Interfaces;
using PasswordVault.Core.Models;
using PasswordVault.Infrastructure.Database.Entities;
using PasswordVault.Infrastructure.Encryption;
using PasswordVault.Infrastructure.Repositories;

namespace PasswordVault.Infrastructure.Services;

/// <summary>
/// 密码记录业务核心（规格书 6.1/6.2）。解锁后构建内存元数据索引
/// （不含密码），列表与搜索只查索引；仅 GetAsync 解密单条完整记录。
/// 任何写操作后索引失效并按需重建（个人规模数据量下重建成本可忽略）。
/// </summary>
public sealed class PasswordService : IPasswordService
{
    private const string Actor = "core";

    private readonly IVaultManager _vault;
    private readonly PasswordRepository _repository;
    private readonly IAuditLogRepository _audit;
    private readonly SemaphoreSlim _indexGate = new(1, 1);

    private List<RecordMetadata>? _index;

    public PasswordService(
        IVaultManager vault,
        PasswordRepository repository,
        IAuditLogRepository audit)
    {
        _vault = vault;
        _repository = repository;
        _audit = audit;
    }

    public async Task<IReadOnlyList<RecordMetadata>> ListAsync(
        string? search = null,
        string? category = null,
        string? tag = null,
        bool favoritesOnly = false,
        CancellationToken ct = default)
    {
        var index = await GetIndexAsync(ct).ConfigureAwait(false);

        IEnumerable<RecordMetadata> query = index;
        if (favoritesOnly)
        {
            query = query.Where(m => m.Favorite);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            query = query.Where(m => string.Equals(m.Category, category.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        if (!string.IsNullOrWhiteSpace(tag))
        {
            query = query.Where(m => m.Tags.Any(t => string.Equals(t.Trim(), tag.Trim(), StringComparison.OrdinalIgnoreCase)));
        }

        if (string.IsNullOrWhiteSpace(search))
        {
            return query
                .OrderByDescending(m => m.Favorite)
                .ThenByDescending(m => m.UpdatedAt)
                .ToList();
        }

        var q = search.Trim();
        return query
            .Select(m => (Meta: m, Score: Score(m, q)))
            .Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Meta.UpdatedAt)
            .Select(x => x.Meta)
            .ToList();
    }

    public async Task<PasswordRecord> GetAsync(string id, CancellationToken ct = default)
    {
        EnsureUnlocked();
        var entity = await _repository.GetByIdAsync(id, ct).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"记录不存在: {id}");
        return DecryptRecord(entity);
    }

    public async Task<PasswordRecord> CreateAsync(PasswordRecord record, CancellationToken ct = default)
    {
        EnsureUnlocked();
        if (string.IsNullOrWhiteSpace(record.Title))
        {
            throw new ArgumentException("标题不能为空", nameof(record));
        }

        if (record.Password.Length == 0)
        {
            throw new ArgumentException("密码不能为空", nameof(record));
        }

        var now = NowMs();
        record.CreatedAt = now;
        record.UpdatedAt = now;

        using var key = AcquireKey();
        var entity = RecordCipher.Encrypt(key.Key, record);
        var ok = await _repository.InsertAsync(entity, ct).ConfigureAwait(false);

        await AuditAsync("create", record.Id, ok).ConfigureAwait(false);
        if (!ok)
        {
            throw new VaultException("记录写入失败");
        }

        InvalidateIndex();
        return record;
    }

    public async Task<PasswordRecord> UpdateAsync(PasswordRecord record, CancellationToken ct = default)
    {
        EnsureUnlocked();
        if (string.IsNullOrWhiteSpace(record.Title))
        {
            throw new ArgumentException("标题不能为空", nameof(record));
        }

        if (record.Password.Length == 0)
        {
            throw new ArgumentException("密码不能为空", nameof(record));
        }

        var existing = await _repository.GetByIdAsync(record.Id, ct).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"记录不存在: {record.Id}");

        record.CreatedAt = existing.CreatedAt;
        record.UpdatedAt = NowMs();

        using var key = AcquireKey();
        var entity = RecordCipher.Encrypt(key.Key, record);
        var ok = await _repository.UpdateAsync(entity, ct).ConfigureAwait(false);

        await AuditAsync("update", record.Id, ok).ConfigureAwait(false);
        if (!ok)
        {
            throw new KeyNotFoundException($"记录不存在: {record.Id}");
        }

        InvalidateIndex();
        return record;
    }

    public async Task<bool> DeleteAsync(string id, CancellationToken ct = default)
    {
        EnsureUnlocked();
        var ok = await _repository.DeleteAsync(id, ct).ConfigureAwait(false);
        await AuditAsync("delete", id, ok).ConfigureAwait(false);
        if (ok)
        {
            InvalidateIndex();
        }

        return ok;
    }

    public async Task<int> DeleteManyAsync(IReadOnlyCollection<string> ids, CancellationToken ct = default)
    {
        EnsureUnlocked();
        if (ids.Count == 0)
        {
            return 0;
        }

        var deleted = await _repository.DeleteManyAsync(ids, ct).ConfigureAwait(false);
        await AuditAsync("delete_many", $"共 {deleted} 条", deleted > 0).ConfigureAwait(false);
        if (deleted > 0)
        {
            InvalidateIndex();
        }

        return deleted;
    }

    public async Task<bool> ToggleFavoriteAsync(string id, CancellationToken ct = default)
    {
        EnsureUnlocked();
        var entity = await _repository.GetByIdAsync(id, ct).ConfigureAwait(false)
            ?? throw new KeyNotFoundException($"记录不存在: {id}");

        var record = DecryptRecord(entity);
        record.Favorite = !record.Favorite;
        record.UpdatedAt = NowMs();

        using var key = AcquireKey();
        var reencrypted = RecordCipher.Encrypt(key.Key, record);
        var ok = await _repository.UpdateAsync(reencrypted, ct).ConfigureAwait(false);

        await AuditAsync("favorite", id, ok).ConfigureAwait(false);
        if (ok)
        {
            InvalidateIndex();
        }

        return ok;
    }

    public async Task<IReadOnlyList<string>> ListCategoriesAsync(CancellationToken ct = default)
    {
        var index = await GetIndexAsync(ct).ConfigureAwait(false);
        return index
            .Where(m => m.Category.Length > 0)
            .Select(m => m.Category)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<IReadOnlyList<string>> ListTagsAsync(CancellationToken ct = default)
    {
        var index = await GetIndexAsync(ct).ConfigureAwait(false);
        return index
            .SelectMany(m => m.Tags)
            .Where(t => t.Trim().Length > 0)
            .Select(t => t.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<int> CountAsync(CancellationToken ct = default)
    {
        EnsureUnlocked();
        return await _repository.CountAsync(ct).ConfigureAwait(false);
    }

    /// <summary>供导入/恢复服务在批量写入后调用，使索引立即失效。</summary>
    public void InvalidateIndex() => Interlocked.Exchange(ref _index, null);

    private async Task<List<RecordMetadata>> GetIndexAsync(CancellationToken ct)
    {
        EnsureUnlocked();
        var index = Volatile.Read(ref _index);
        if (index is not null)
        {
            return index;
        }

        await _indexGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            index = Volatile.Read(ref _index);
            if (index is not null)
            {
                return index;
            }

            var rows = await _repository.GetAllAsync(ct).ConfigureAwait(false);
            using var key = AcquireKey();
            var built = new List<RecordMetadata>(rows.Count);
            foreach (var row in rows)
            {
                built.Add(RecordMetadata.From(DecryptRecord(key.Key, row)));
            }

            Volatile.Write(ref _index, built);
            return built;
        }
        finally
        {
            _indexGate.Release();
        }
    }

    private PasswordRecord DecryptRecord(PasswordEntity entity)
    {
        using var key = AcquireKey();
        return DecryptRecord(key.Key, entity);
    }

    private static PasswordRecord DecryptRecord(byte[] dek, PasswordEntity entity)
    {
        return RecordCipher.Decrypt(dek, entity)
            ?? throw new VaultCorruptedException($"记录 {entity.Id} 解密失败（密文损坏或密钥不匹配）");
    }

    private Core.Security.VaultKey AcquireKey() => _vault.AcquireKey();

    private void EnsureUnlocked()
    {
        if (_vault.State != VaultState.Unlocked)
        {
            throw new VaultLockedException("保险库未解锁");
        }
    }

    private async Task AuditAsync(string action, string recordId, bool success) =>
        await _audit.InsertAsync(Actor, action, recordId, success ? "success" : "failure")
            .ConfigureAwait(false);

    private static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    /// <summary>简单字段加权评分：标题 &gt; 用户名 &gt; URL &gt; 标签 &gt; 分类 &gt; 备注。</summary>
    private static int Score(RecordMetadata m, string query)
    {
        var score = 0;
        if (Matches(m.Title, query))
        {
            score += StartsWith(m.Title, query) ? 15 : 10;
        }

        if (Matches(m.UserName, query))
        {
            score += 6;
        }

        if (Matches(m.Url, query))
        {
            score += 5;
        }

        if (m.Tags.Any(t => Matches(t, query)))
        {
            score += 4;
        }

        if (Matches(m.Category, query))
        {
            score += 3;
        }

        if (Matches(m.Notes, query))
        {
            score += 1;
        }

        return score;
    }

    private static bool Matches(string field, string query) =>
        field.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static bool StartsWith(string field, string query) =>
        field.StartsWith(query, StringComparison.OrdinalIgnoreCase);
}
