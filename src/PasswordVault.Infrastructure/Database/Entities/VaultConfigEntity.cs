namespace PasswordVault.Infrastructure.Database.Entities;

/// <summary>
/// vault_config 表行（id 固定为 1）。只存密钥封装参数，
/// 禁止出现主密码、DEK 明文或任何记录明文。
/// </summary>
public sealed class VaultConfigEntity
{
    public long Id { get; set; } = 1;
    public byte[] Salt { get; set; } = [];
    public string KdfAlgorithm { get; set; } = string.Empty;
    public string KdfParameters { get; set; } = string.Empty;
    public byte[] WrappedDek { get; set; } = [];
    public byte[] DekNonce { get; set; } = [];
    public byte[] DekTag { get; set; } = [];
    public long KeyVersion { get; set; }
    public long CreatedAt { get; set; }
}
