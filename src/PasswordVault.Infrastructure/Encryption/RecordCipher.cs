using System.Text;
using System.Text.Json;
using PasswordVault.Core.Models;
using PasswordVault.Infrastructure.Database.Entities;

namespace PasswordVault.Infrastructure.Encryption;

/// <summary>
/// 记录级加解密：整条记录 JSON 用 DEK 做 AES-256-GCM，
/// AAD 绑定记录 Id，防止密文在记录之间被调换（规格书 4.4/5.2）。
/// </summary>
public static class RecordCipher
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static PasswordEntity Encrypt(ReadOnlySpan<byte> dek, PasswordRecord record)
    {
        var plaintext = JsonSerializer.SerializeToUtf8Bytes(record, JsonOptions);
        var aad = Encoding.UTF8.GetBytes(record.Id);
        var (nonce, ciphertext, tag) = AesGcmCipher.Encrypt(dek, plaintext, aad);
        return new PasswordEntity
        {
            Id = record.Id,
            EncryptedData = ciphertext,
            Nonce = nonce,
            AuthTag = tag,
            CreatedAt = record.CreatedAt,
            UpdatedAt = record.UpdatedAt,
        };
    }

    /// <summary>解密并反序列化；认证失败或结构损坏返回 null（调用方按 VaultCorruptedException 处理）。</summary>
    public static PasswordRecord? Decrypt(ReadOnlySpan<byte> dek, PasswordEntity entity)
    {
        var aad = Encoding.UTF8.GetBytes(entity.Id);
        if (!AesGcmCipher.TryDecrypt(dek, entity.Nonce, entity.EncryptedData, entity.AuthTag,
                out var plaintext, aad))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<PasswordRecord>(plaintext, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
