using System.Security.Cryptography;
using PasswordVault.Core.Exceptions;

namespace PasswordVault.Infrastructure.Encryption;

/// <summary>
/// AES-256-GCM（System.Security.Cryptography，规格书 5.2）：
/// 32 字节密钥、12 字节随机 Nonce、16 字节认证标签，每次加密生成新 Nonce。
/// 认证失败必须拒绝返回任何明文。
/// </summary>
public static class AesGcmCipher
{
    public const int KeySize = 32;
    public const int NonceSize = 12;
    public const int TagSize = 16;

    public static (byte[] Nonce, byte[] Ciphertext, byte[] Tag) Encrypt(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> additionalData = default)
    {
        if (key.Length != KeySize)
        {
            throw new ArgumentException($"AES-256 密钥必须为 {KeySize} 字节", nameof(key));
        }

        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(nonce, plaintext, ciphertext, tag, additionalData);

        return (nonce, ciphertext, tag);
    }

    /// <summary>解密并认证；篡改或密钥错误抛 CryptographicException，且不返回明文。</summary>
    public static byte[] Decrypt(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag,
        ReadOnlySpan<byte> additionalData = default)
    {
        if (key.Length != KeySize)
        {
            throw new ArgumentException($"AES-256 密钥必须为 {KeySize} 字节", nameof(key));
        }

        if (nonce.Length != NonceSize || tag.Length != TagSize)
        {
            throw new VaultCorruptedException("密文结构不合法（Nonce 或 Tag 长度错误）");
        }

        var plaintext = new byte[ciphertext.Length];
        using var aes = new AesGcm(key, TagSize);
        aes.Decrypt(nonce, ciphertext, tag, plaintext, additionalData);
        return plaintext;
    }

    /// <summary>尝试解密；认证失败返回 false（用于主密码验证等可预期失败路径）。</summary>
    public static bool TryDecrypt(
        ReadOnlySpan<byte> key,
        ReadOnlySpan<byte> nonce,
        ReadOnlySpan<byte> ciphertext,
        ReadOnlySpan<byte> tag,
        out byte[] plaintext,
        ReadOnlySpan<byte> additionalData = default)
    {
        try
        {
            plaintext = Decrypt(key, nonce, ciphertext, tag, additionalData);
            return true;
        }
        catch (CryptographicException)
        {
            plaintext = [];
            return false;
        }
    }
}
