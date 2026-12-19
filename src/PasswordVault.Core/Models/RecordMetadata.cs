namespace PasswordVault.Core.Models;

/// <summary>
/// 记录元数据：搜索索引与列表使用的形态，刻意不含密码字段——
/// 搜索结果不返回密码（规格书 6.2），密码只在显式获取/揭示时解密。
/// </summary>
public sealed class RecordMetadata
{
    public required string Id { get; init; }

    public required string Title { get; init; }

    public required string UserName { get; init; }

    public required string Url { get; init; }

    public required string Category { get; init; }

    public required IReadOnlyList<string> Tags { get; init; }

    public required string Notes { get; init; }

    public required bool Favorite { get; init; }

    public required long CreatedAt { get; init; }

    public required long UpdatedAt { get; init; }

    public static RecordMetadata From(PasswordRecord record) => new()
    {
        Id = record.Id,
        Title = record.Title,
        UserName = record.UserName,
        Url = record.Url,
        Category = record.Category,
        Tags = record.Tags.AsReadOnly(),
        Notes = record.Notes,
        Favorite = record.Favorite,
        CreatedAt = record.CreatedAt,
        UpdatedAt = record.UpdatedAt,
    };
}
