using System.Security.Cryptography;
using System.Text;
using PasswordVault.Core.Exceptions;
using PasswordVault.Infrastructure.Encryption;

namespace PasswordVault.Security.Tests;

public class AesGcmCipherTests
{
    private static readonly byte[] Key = RandomNumberGenerator.GetBytes(32);
    private static readonly byte[] Aad = "context"u8.ToArray();

    [Fact]
    public void 加解密往返成功_含中文与AAD()
    {
        var plaintext = Encoding.UTF8.GetBytes("生产服务器-administrator-密码！@#");

        var (nonce, ciphertext, tag) = AesGcmCipher.Encrypt(Key, plaintext, Aad);
        var decrypted = AesGcmCipher.Decrypt(Key, nonce, ciphertext, tag, Aad);

        Assert.Equal(plaintext, decrypted);
    }

    [Fact]
    public void Nonce每次加密都不同()
    {
        var plaintext = "same"u8.ToArray();
        var nonces = new HashSet<string>();
        for (var i = 0; i < 100; i++)
        {
            var (nonce, _, _) = AesGcmCipher.Encrypt(Key, plaintext);
            nonces.Add(Convert.ToHexString(nonce));
        }

        Assert.Equal(100, nonces.Count);
    }

    [Fact]
    public void 篡改密文被拒绝()
    {
        var (nonce, ciphertext, tag) = AesGcmCipher.Encrypt(Key, "data"u8.ToArray());
        ciphertext[0] ^= 0xFF;

        Assert.ThrowsAny<CryptographicException>(() => AesGcmCipher.Decrypt(Key, nonce, ciphertext, tag));
    }

    [Fact]
    public void 篡改认证标签被拒绝()
    {
        var (nonce, ciphertext, tag) = AesGcmCipher.Encrypt(Key, "data"u8.ToArray());
        tag[5] ^= 0xFF;

        Assert.ThrowsAny<CryptographicException>(() => AesGcmCipher.Decrypt(Key, nonce, ciphertext, tag));
    }

    [Fact]
    public void 错误密钥被拒绝()
    {
        var (nonce, ciphertext, tag) = AesGcmCipher.Encrypt(Key, "data"u8.ToArray());
        var wrongKey = RandomNumberGenerator.GetBytes(32);

        Assert.ThrowsAny<CryptographicException>(() => AesGcmCipher.Decrypt(wrongKey, nonce, ciphertext, tag));
    }

    [Fact]
    public void 错误AAD被拒绝()
    {
        var (nonce, ciphertext, tag) = AesGcmCipher.Encrypt(Key, "data"u8.ToArray(), Aad);

        Assert.ThrowsAny<CryptographicException>(
            () => AesGcmCipher.Decrypt(Key, nonce, ciphertext, tag, "other!"u8.ToArray()));
    }

    [Fact]
    public void 空明文往返成功()
    {
        var empty = Array.Empty<byte>();
        var (nonce, ciphertext, tag) = AesGcmCipher.Encrypt(Key, empty);
        var decrypted = AesGcmCipher.Decrypt(Key, nonce, ciphertext, tag);

        Assert.Empty(ciphertext);
        Assert.Equal(empty, decrypted);
    }

    [Fact]
    public void 非法密钥长度抛异常()
    {
        Assert.Throws<ArgumentException>(
            () => AesGcmCipher.Encrypt(RandomNumberGenerator.GetBytes(16), "x"u8.ToArray()));
    }

    [Fact]
    public void 非法Nonce或Tag长度视为数据损坏()
    {
        var (nonce, ciphertext, tag) = AesGcmCipher.Encrypt(Key, "x"u8.ToArray());

        Assert.Throws<VaultCorruptedException>(
            () => AesGcmCipher.Decrypt(Key, nonce[..11], ciphertext, tag));
        Assert.Throws<VaultCorruptedException>(
            () => AesGcmCipher.Decrypt(Key, nonce, ciphertext, tag[..15]));
    }

    [Fact]
    public void TryDecrypt认证失败返回false且不返回明文()
    {
        var (nonce, ciphertext, tag) = AesGcmCipher.Encrypt(Key, "secret"u8.ToArray());
        ciphertext[^1] ^= 0xFF;

        var ok = AesGcmCipher.TryDecrypt(Key, nonce, ciphertext, tag, out var plaintext);

        Assert.False(ok);
        Assert.NotNull(plaintext);
        Assert.Empty(plaintext);
    }
}
