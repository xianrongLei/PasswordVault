using System.Text.Json;
using PasswordVault.Core.Exceptions;
using PasswordVault.Core.Import;
using PasswordVault.Core.Interfaces;
using PasswordVault.Core.Models;
using PasswordVault.Infrastructure.Encryption;
using PasswordVault.Infrastructure.Repositories;

namespace PasswordVault.Infrastructure.Services;

/// <summary>
/// CSV / JSON 导入（规格书 7.8）。预览为纯解析不写库；
/// 确认导入时整批加密后单事务写入，任何失败整批回滚。
/// 列名支持中英文别名（常见密码管理器的导出格式）。
/// </summary>
public sealed class ImportService : IImportService
{
    private static readonly Dictionary<string, string> HeaderAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["title"] = "title", ["name"] = "title", ["标题"] = "title", ["名称"] = "title",
        ["username"] = "username", ["user"] = "username", ["account"] = "username",
        ["用户名"] = "username", ["账号"] = "username", ["账户"] = "username",
        ["password"] = "password", ["密码"] = "password",
        ["url"] = "url", ["uri"] = "url", ["website"] = "url", ["site"] = "url",
        ["网址"] = "url", ["链接"] = "url",
        ["notes"] = "notes", ["note"] = "notes", ["comment"] = "notes",
        ["备注"] = "notes", ["注释"] = "notes",
        ["favorite"] = "favorite", ["fav"] = "favorite", ["收藏"] = "favorite",
        ["tags"] = "tags", ["tag"] = "tags", ["标签"] = "tags",
        ["category"] = "category", ["group"] = "category",
        ["分类"] = "category", ["分组"] = "category",
        ["id"] = "id",
    };

    private static readonly string[] TrueValues = ["1", "true", "yes", "y", "是"];

    private readonly IVaultManager _vault;
    private readonly PasswordRepository _repository;
    private readonly PasswordService _passwordService;
    private readonly IAuditLogRepository _audit;

    public ImportService(
        IVaultManager vault,
        PasswordRepository repository,
        PasswordService passwordService,
        IAuditLogRepository audit)
    {
        _vault = vault;
        _repository = repository;
        _passwordService = passwordService;
        _audit = audit;
    }

    public ImportPreview PreviewCsv(string csvText)
    {
        var preview = new ImportPreview { SourceFormat = "csv" };
        var rows = CsvParser.Parse(csvText);
        var dataRows = rows.Where(r => !(r.Length == 1 && r[0].Trim().Length == 0)).ToList();
        if (dataRows.Count == 0)
        {
            preview.Issues.Add(new ImportIssue { Line = 1, Message = "文件为空" });
            return preview;
        }

        // 表头 → 列索引映射
        var columns = new Dictionary<string, int>();
        var header = dataRows[0];
        for (var i = 0; i < header.Length; i++)
        {
            var name = header[i].Trim().TrimStart('\uFEFF');
            if (HeaderAliases.TryGetValue(name, out var canonical) && !columns.ContainsKey(canonical))
            {
                columns[canonical] = i;
            }
        }

        if (!columns.ContainsKey("title") || !columns.ContainsKey("password"))
        {
            preview.Issues.Add(new ImportIssue
            {
                Line = 1,
                Message = "表头必须包含 标题(title) 和 密码(password) 列",
            });
            return preview;
        }

        preview.TotalRows = dataRows.Count - 1;
        for (var r = 1; r < dataRows.Count; r++)
        {
            var row = dataRows[r];
            var line = r + 1;
            string Cell(string canonical) =>
                columns.TryGetValue(canonical, out var idx) && idx < row.Length ? row[idx].Trim() : string.Empty;

            var title = Cell("title");
            var password = Cell("password");
            if (title.Length == 0)
            {
                preview.Issues.Add(new ImportIssue { Line = line, Message = "缺少标题，已跳过" });
                continue;
            }

            if (password.Length == 0)
            {
                preview.Issues.Add(new ImportIssue { Line = line, Message = "缺少密码，已跳过" });
                continue;
            }

            preview.Records.Add(BuildRecord(
                title, password,
                Cell("username"), Cell("url"), Cell("notes"),
                Cell("category"), SplitTags(Cell("tags")),
                TrueValues.Contains(Cell("favorite").ToLowerInvariant()),
                Cell("id")));
        }

        return preview;
    }

    public ImportPreview PreviewJson(string jsonText)
    {
        var preview = new ImportPreview { SourceFormat = "json" };
        List<JsonElement> items;
        try
        {
            using var document = JsonDocument.Parse(jsonText);
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                items = root.EnumerateArray().Select(Clone).ToList();
            }
            else if (root.ValueKind == JsonValueKind.Object &&
                     TryGetAny(root, out var array, "items", "records", "entries", "data") &&
                     array.ValueKind == JsonValueKind.Array)
            {
                items = array.EnumerateArray().Select(Clone).ToList();
            }
            else
            {
                preview.Issues.Add(new ImportIssue { Line = 1, Message = "JSON 根节点必须是数组或含 items/records 数组的对象" });
                return preview;
            }
        }
        catch (JsonException ex)
        {
            preview.Issues.Add(new ImportIssue { Line = 1, Message = $"JSON 解析失败: {ex.Message}" });
            return preview;
        }

        preview.TotalRows = items.Count;
        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var line = i + 1;
            if (item.ValueKind != JsonValueKind.Object)
            {
                preview.Issues.Add(new ImportIssue { Line = line, Message = "条目不是对象，已跳过" });
                continue;
            }

            var title = FindString(item, "title", "name", "标题", "名称");
            var password = FindString(item, "password", "密码");
            if (title.Length == 0 || password.Length == 0)
            {
                preview.Issues.Add(new ImportIssue
                {
                    Line = line,
                    Message = title.Length == 0 ? "缺少标题，已跳过" : "缺少密码，已跳过",
                });
                continue;
            }

            var favorite = FindAny(item, "favorite", "fav", "收藏") is { ValueKind: JsonValueKind.True };
            var tags = FindAny(item, "tags", "tag", "标签") switch
            {
                { ValueKind: JsonValueKind.Array } el => el.EnumerateArray()
                    .Where(e => e.ValueKind == JsonValueKind.String)
                    .Select(e => e.GetString()!.Trim())
                    .Where(t => t.Length > 0)
                    .ToList(),
                { ValueKind: JsonValueKind.String } el => SplitTags(el.GetString() ?? string.Empty),
                _ => [],
            };

            preview.Records.Add(BuildRecord(
                title, password,
                FindString(item, "username", "user", "用户名", "账号"),
                FindString(item, "url", "uri", "网址", "链接"),
                FindString(item, "notes", "note", "备注"),
                FindString(item, "category", "group", "分类", "分组"),
                tags, favorite,
                FindString(item, "id")));
        }

        return preview;
    }

    public async Task<ImportResult> ImportAsync(ImportPreview preview, CancellationToken ct = default)
    {
        if (_vault.State != VaultState.Unlocked)
        {
            throw new VaultLockedException("保险库未解锁，无法导入");
        }

        var result = new ImportResult();
        if (preview.Records.Count == 0)
        {
            return result;
        }

        var existingIds = await _repository.GetAllIdsAsync(ct).ConfigureAwait(false);
        var toInsert = new List<Database.Entities.PasswordEntity>(preview.Records.Count);
        using var key = _vault.AcquireKey();
        foreach (var record in preview.Records)
        {
            if (existingIds.Contains(record.Id))
            {
                result.Skipped++;
                result.Issues.Add(new ImportIssue { Line = 0, Message = $"记录 Id 已存在，已跳过: {record.Title}" });
                continue;
            }

            toInsert.Add(RecordCipher.Encrypt(key.Key, record));
        }

        try
        {
            result.Imported = await _repository.InsertManyAsync(toInsert, ct).ConfigureAwait(false);
        }
        catch
        {
            // 单事务已回滚：要么全部写入，要么一条都没有（规格书 7.8）
            result.Imported = 0;
            await _audit.InsertAsync("core", "import", null, "failure", ct).ConfigureAwait(false);
            throw;
        }

        _passwordService.InvalidateIndex();
        await _audit.InsertAsync("core", "import", null, "success", ct).ConfigureAwait(false);
        return result;
    }

    private static PasswordRecord BuildRecord(
        string title, string password, string userName, string url, string notes,
        string category, List<string> tags, bool favorite, string id)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        return new PasswordRecord
        {
            Id = Guid.TryParse(id, out var parsed) ? parsed.ToString("N") : Guid.NewGuid().ToString("N"),
            Title = title,
            Password = password,
            UserName = userName,
            Url = url,
            Notes = notes,
            Category = category,
            Tags = tags,
            Favorite = favorite,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    private static List<string> SplitTags(string text) =>
        text.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static JsonElement Clone(JsonElement el) => el.Clone();

    private static bool TryGetAny(JsonElement obj, out JsonElement value, params string[] names)
    {
        foreach (var name in names)
        {
            if (obj.TryGetProperty(name, out value))
            {
                return true;
            }
        }

        value = default;
        return false;
    }

    private static JsonElement? FindAny(JsonElement obj, params string[] names)
    {
        // 属性名大小写不敏感匹配（不同导出工具风格不一）
        foreach (var name in names)
        {
            if (obj.TryGetProperty(name, out var exact))
            {
                return exact.Clone();
            }

            foreach (var prop in obj.EnumerateObject())
            {
                if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return prop.Value.Clone();
                }
            }
        }

        return null;
    }

    private static string FindString(JsonElement obj, params string[] names) =>
        FindAny(obj, names) switch
        {
            { ValueKind: JsonValueKind.String } el => el.GetString()?.Trim() ?? string.Empty,
            _ => string.Empty,
        };
}
