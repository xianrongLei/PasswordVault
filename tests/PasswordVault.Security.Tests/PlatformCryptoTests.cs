using System.Security.Cryptography;
using System.Text;

namespace PasswordVault.Security.Tests;

/// <summary>
/// 阶段 1：验证本机平台加密栈可用（AES-256-GCM、CSPRNG），为阶段 2 加密模块铺路。
/// 正式加密与密钥管理测试在阶段 2 补充。
/// </summary>
public class PlatformCryptoTests
{
    [Fact]
    public void CSPRNG生成32字节唯一密钥()
    {
        var a = RandomNumberGenerator.GetBytes(32);
        var b = RandomNumberGenerator.GetBytes(32);

        Assert.Equal(32, a.Length);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void AES256GCM加解密往返成功_含中文明文()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plaintext = Encoding.UTF8.GetBytes("生产服务器-密码-测试");

        using var aes = new AesGcm(key, 16);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        aes.Encrypt(nonce, plaintext, ciphertext, tag);

        var decrypted = new byte[ciphertext.Length];
        aes.Decrypt(nonce, ciphertext, tag, decrypted);

        Assert.Equal(plaintext, decrypted);
    }

    [Fact]
    public void AES256GCM篡改密文被拒绝()
    {
        var key = RandomNumberGenerator.GetBytes(32);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var plaintext = Encoding.UTF8.GetBytes("tamper-test");

        using var aes = new AesGcm(key, 16);
        var ciphertext = new byte[plaintext.Length];
        var tag = new byte[16];
        aes.Encrypt(nonce, plaintext, ciphertext, tag);
        ciphertext[0] ^= 0xFF;

        var decrypted = new byte[ciphertext.Length];
        Assert.ThrowsAny<CryptographicException>(
            () => aes.Decrypt(nonce, ciphertext, tag, decrypted));
    }
}
