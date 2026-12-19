namespace PasswordVault.Core.Interfaces;

public enum RestoreMode
{
    /// <summary>按 Id 合并，已存在的记录跳过。</summary>
    MergeSkipExisting = 0,

    /// <summary>清空当前全部记录后导入备份内容（同一事务，失败回滚）。</summary>
    ReplaceAll = 1,
}

public sealed record BackupResult(int RecordCount, long Bytes);

public sealed record RestoreResult(int Imported, int Skipped, long Bytes);

/// <summary>
/// 加密备份与恢复（规格书 7.7）。备份文件 .pvb 自带独立的
/// 备份口令 → KEK → DEK 信封，不依赖当前保险库的主密码。
/// </summary>
public interface IBackupService
{
    Task<BackupResult> CreateBackupAsync(
        string filePath, string backupPassword, CancellationToken ct = default);

    Task<RestoreResult> RestoreBackupAsync(
        string filePath, string backupPassword, RestoreMode mode, CancellationToken ct = default);
}
