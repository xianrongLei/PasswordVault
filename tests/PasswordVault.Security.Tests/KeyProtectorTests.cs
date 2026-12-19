using System.Security.Cryptography;
using PasswordVault.Infrastructure.Encryption;

namespace PasswordVault.Security.Tests;

public class KeyProtectorTests
{
    [Fact]
    public void 封装解封往返_DEK一致()
    {
        var kek = RandomNumberGenerator.GetBytes(32);
        var dek = RandomNumberGenerator.GetBytes(32);

        var (wrapped, nonce, tag) = KeyProtector.Wrap(kek, 1, dek);
        var unwrapped = KeyProtector.Unwrap(kek, 1, wrapped, nonce, tag);

        Assert.Equal(dek, unwrapped);
    }

    [Fact]
    public void 封装结果不包含DEK明文()
    {
        var kek = RandomNumberGenerator.GetBytes(32);
        var dek = RandomNumberGenerator.GetBytes(32);

        var (wrapped, _, _) = KeyProtector.Wrap(kek, 1, dek);

        Assert.NotEqual(dek, wrapped);
    }

    [Fact]
    public void 错误KEK解封返回null()
    {
        var kek = RandomNumberGenerator.GetBytes(32);
        var wrongKek = RandomNumberGenerator.GetBytes(32);
        var dek = RandomNumberGenerator.GetBytes(32);

        var (wrapped, nonce, tag) = KeyProtector.Wrap(kek, 1, dek);

        Assert.Null(KeyProtector.Unwrap(wrongKek, 1, wrapped, nonce, tag));
    }

    [Fact]
    public void key_version不匹配返回null()
    {
        var kek = RandomNumberGenerator.GetBytes(32);
        var dek = RandomNumberGenerator.GetBytes(32);

        var (wrapped, nonce, tag) = KeyProtector.Wrap(kek, 1, dek);

        // AAD 绑定了版本号：把 v1 的封装结果按 v2 解必须失败
        Assert.Null(KeyProtector.Unwrap(kek, 2, wrapped, nonce, tag));
    }
}
