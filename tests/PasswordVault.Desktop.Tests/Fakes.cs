using PasswordVault.Core.Exceptions;
using PasswordVault.Core.Interfaces;
using PasswordVault.Core.Models;
using PasswordVault.Core.Security;

namespace PasswordVault.Desktop.Tests;

/// <summary>内存版 IVaultManager：只模拟状态机与主密码校验。</summary>
internal sealed class FakeVault : IVaultManager
{
    public VaultState State { get; private set; } = VaultState.NotInitialized;
    public bool Initialized { get; private set; }
    public string CorrectMasterPassword { get; set; } = "mmpwd";

    public Task InitializeAsync(string masterPassword, CancellationToken ct = default)
    {
        Initialized = true;
        State = VaultState.Unlocked;
        return Task.CompletedTask;
    }

    public Task UnlockAsync(string masterPassword, CancellationToken ct = default)
    {
        if (masterPassword != CorrectMasterPassword)
        {
            throw new IncorrectMasterPasswordException();
        }

        State = VaultState.Unlocked;
        return Task.CompletedTask;
    }

    public void Lock() => State = Initialized ? VaultState.Locked : VaultState.NotInitialized;

    public VaultKey AcquireKey() =>
        State == VaultState.Unlocked
            ? new VaultKey(new byte[32], 1)
            : throw new VaultLockedException();

    public List<(string Old, string New)> PasswordChanges { get; } = new();

    public Task ChangeMasterPasswordAsync(string oldPassword, string newPassword, CancellationToken ct = default)
    {
        if (oldPassword != CorrectMasterPassword)
        {
            throw new IncorrectMasterPasswordException();
        }

        CorrectMasterPassword = newPassword;
        PasswordChanges.Add((oldPassword, newPassword));
        State = VaultState.Unlocked; // 真实实现：重封装 DEK 后处于解锁态（规格书 5.5）
        return Task.CompletedTask;
    }

    public Task RefreshStateAsync(CancellationToken ct = default) => Task.CompletedTask;

    public void Dispose() => Lock();
}

/// <summary>内存版 IPasswordService：实现与真实服务一致的搜索/分类/收藏过滤语义。</summary>
internal sealed class FakePasswords : IPasswordService
{
    public readonly List<PasswordRecord> Store = [];

    public Task<IReadOnlyList<RecordMetadata>> ListAsync(
        string? search = null,
        string? category = null,
        string? tag = null,
        bool favoritesOnly = false,
        CancellationToken ct = default)
    {
        IEnumerable<PasswordRecord> seq = Store;

        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = search.Trim();
            seq = seq.Where(r =>
                Contains(r.Title, q) || Contains(r.UserName, q) || Contains(r.Url, q) ||
                Contains(r.Category, q) || r.Tags.Any(t => Contains(t, q)));
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            seq = seq.Where(r => string.Equals(r.Category, category, StringComparison.OrdinalIgnoreCase));
        }

        if (favoritesOnly)
        {
            seq = seq.Where(r => r.Favorite);
        }

        return Task.FromResult((IReadOnlyList<RecordMetadata>)seq.Select(ToMeta).ToList());
    }

    public Task<PasswordRecord> GetAsync(string id, CancellationToken ct = default)
    {
        var record = Store.FirstOrDefault(r => r.Id == id)
            ?? throw new KeyNotFoundException(id);
        return Task.FromResult(record);
    }

    public Task<PasswordRecord> CreateAsync(PasswordRecord record, CancellationToken ct = default)
    {
        Store.Add(record);
        return Task.FromResult(record);
    }

    public Task<PasswordRecord> UpdateAsync(PasswordRecord record, CancellationToken ct = default)
    {
        var index = Store.FindIndex(r => r.Id == record.Id);
        if (index >= 0)
        {
            Store[index] = record;
        }

        return Task.FromResult(record);
    }

    public Task<bool> DeleteAsync(string id, CancellationToken ct = default) =>
        Task.FromResult(Store.RemoveAll(r => r.Id == id) > 0);

    public Task<int> DeleteManyAsync(IReadOnlyCollection<string> ids, CancellationToken ct = default) =>
        Task.FromResult(Store.RemoveAll(r => ids.Contains(r.Id)));

    public Task<bool> ToggleFavoriteAsync(string id, CancellationToken ct = default)
    {
        var record = Store.First(r => r.Id == id);
        record.Favorite = !record.Favorite;
        return Task.FromResult(record.Favorite);
    }

    public Task<IReadOnlyList<string>> ListCategoriesAsync(CancellationToken ct = default) =>
        Task.FromResult((IReadOnlyList<string>)Store
            .Select(r => r.Category)
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct()
            .ToList());

    public Task<IReadOnlyList<string>> ListTagsAsync(CancellationToken ct = default) =>
        Task.FromResult((IReadOnlyList<string>)Store.SelectMany(r => r.Tags).Distinct().ToList());

    public Task<int> CountAsync(CancellationToken ct = default) => Task.FromResult(Store.Count);

    private static bool Contains(string value, string query) =>
        value.Contains(query, StringComparison.OrdinalIgnoreCase);

    internal static RecordMetadata ToMeta(PasswordRecord r) => RecordMetadata.From(r);
}

internal sealed class FakeImport : IImportService
{
    public ImportPreview PreviewCsv(string csvText) => new() { SourceFormat = "csv" };

    public ImportPreview PreviewJson(string jsonText) => new() { SourceFormat = "json" };

    public Task<ImportResult> ImportAsync(ImportPreview preview, CancellationToken ct = default) =>
        Task.FromResult(new ImportResult { Imported = preview.Records.Count });
}

internal sealed class FakeBackup : IBackupService
{
    public Task<BackupResult> CreateBackupAsync(string filePath, string backupPassword, CancellationToken ct = default) =>
        Task.FromResult(new BackupResult(0, 0));

    public Task<RestoreResult> RestoreBackupAsync(
        string filePath, string backupPassword, RestoreMode mode, CancellationToken ct = default) =>
        Task.FromResult(new RestoreResult(0, 0, 0));
}

internal sealed class FakeClipboard : IClipboardService
{
    public readonly List<(string Text, int ClearAfterSeconds)> SecretCopies = [];
    public readonly List<string> TextCopies = [];

    public void CopySecret(string text, int clearAfterSeconds) => SecretCopies.Add((text, clearAfterSeconds));

    public void CopyText(string text) => TextCopies.Add(text);
}

internal static class TestRecords
{
    public static PasswordRecord Make(string id, string title, string category, bool favorite = false, string pwd = "s3cret!") =>
        new()
        {
            Id = id,
            Title = title,
            UserName = "user-" + id,
            Password = pwd,
            Url = "https://example.com",
            Category = category,
            Tags = ["t1"],
            Favorite = favorite,
            CreatedAt = 100,
            UpdatedAt = 100,
        };
}
