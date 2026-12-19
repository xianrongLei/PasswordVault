namespace PasswordVault.Core.Models;

/// <summary>
/// 密码记录（明文形态）。整条记录序列化为 JSON 后用 DEK 做 AES-256-GCM
/// 加密再写入 passwords 表（规格书 4.4：标题、用户名、密码、URL、备注等
/// 全部进入密文，数据库中没有可用的明文字段）。
/// </summary>
public sealed class PasswordRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    public string Title { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public string Password { get; set; } = string.Empty;

    public string Url { get; set; } = string.Empty;

    public string Notes { get; set; } = string.Empty;

    public bool Favorite { get; set; }

    public List<string> Tags { get; set; } = [];

    public string Category { get; set; } = string.Empty;

    /// <summary>自定义字段（规格书 7.2 详情字段），随记录一起加密存储。</summary>
    public Dictionary<string, string> CustomFields { get; set; } = [];

    /// <summary>Unix 毫秒时间戳（UTC）。</summary>
    public long CreatedAt { get; set; }

    /// <summary>Unix 毫秒时间戳（UTC）。</summary>
    public long UpdatedAt { get; set; }
}
