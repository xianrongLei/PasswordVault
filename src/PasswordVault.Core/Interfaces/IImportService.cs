using PasswordVault.Core.Models;

namespace PasswordVault.Core.Interfaces;

public sealed class ImportIssue
{
    public required int Line { get; init; }

    public required string Message { get; init; }
}

/// <summary>导入预览：解析结果 + 问题清单，用户确认后才写库（规格书 7.8）。</summary>
public sealed class ImportPreview
{
    public required string SourceFormat { get; init; }

    public int TotalRows { get; set; }

    public List<PasswordRecord> Records { get; } = [];

    public List<ImportIssue> Issues { get; } = [];
}

public sealed class ImportResult
{
    public int Imported { get; set; }

    public int Skipped { get; set; }

    public List<ImportIssue> Issues { get; } = [];
}

/// <summary>CSV / JSON 导入（规格书 6.1/7.8）。预览为纯解析不写库；导入整体事务，失败回滚。</summary>
public interface IImportService
{
    ImportPreview PreviewCsv(string csvText);

    ImportPreview PreviewJson(string jsonText);

    Task<ImportResult> ImportAsync(ImportPreview preview, CancellationToken ct = default);
}
