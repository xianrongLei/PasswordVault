using System.Security.Cryptography;
using System.Text;

namespace PasswordVault.Infrastructure.Encryption;

/// <summary>
/// 信封加密（规格书 5.1）：KEK 封装/解封 DEK。
/// AAD 绑定 key_version，防止把旧版本的封装结果回填冒充新密钥。
/// </summary>
public static class KeyProtector
{
    private static byte[] AdditionalData(long keyVersion) =>
        Encoding.UTF8.GetBytes($"PasswordVault.DEK.v{keyVersion}");

    public static (byte[] WrappedDek, byte[] Nonce, byte[] Tag) Wrap(
        ReadOnlySpan<byte> kek,
        long keyVersion,
        ReadOnlySpan<byte> dek)
    {
        // 注意：Encrypt 返回 (Nonce, Ciphertext, Tag)，元组按位置映射，必须显式换序
        var (nonce, ciphertext, tag) = AesGcmCipher.Encrypt(kek, dek, AdditionalData(keyVersion));
        return (ciphertext, nonce, tag);
    }

    /// <summary>解封 DEK；主密码错误或数据被篡改返回 null（不抛异常，便于上层映射错误）。</summary>
    public static byte[]? Unwrap(
        ReadOnlySpan<byte> kek,
        long keyVersion,
        ReadOnlySpan<byte> wrappedDek,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> tag)
    {
        return AesGcmCipher.TryDecrypt(kek, nonce, wrappedDek, tag, out var dek, AdditionalData(keyVersion))
            ? dek
            : null;
    }
}
