namespace PasswordVault.Infrastructure.Database.Entities;

/// <summary>passwords 表行：整条记录密文 + 独立 Nonce/Tag（规格书 4.4）。</summary>
public sealed class PasswordEntity
{
    public required string Id { get; init; }

    public required byte[] EncryptedData { get; init; }

    public required byte[] Nonce { get; init; }

    public required byte[] AuthTag { get; init; }

    public required long CreatedAt { get; init; }

    public required long UpdatedAt { get; init; }
}
