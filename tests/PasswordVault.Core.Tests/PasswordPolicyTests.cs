using PasswordVault.Core.Exceptions;
using PasswordVault.Core.Security;

namespace PasswordVault.Core.Tests;

public class PasswordPolicyTests
{
    [Theory]
    [InlineData("Correct-Horse-9!")]
    [InlineData("我的主密码很安全2026")]
    [InlineData("a-long-but-plain-passphrase")]
    public void 合法主密码通过(string password)
    {
        PasswordPolicy.Validate(password);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t ")]
    public void 空或空白主密码被拒绝(string? password)
    {
        Assert.Throws<WeakMasterPasswordException>(() => PasswordPolicy.Validate(password));
    }

    [Theory]
    [InlineData("Ab1!")]
    [InlineData("1234567")]
    public void 少于最小长度被拒绝(string password)
    {
        Assert.Throws<WeakMasterPasswordException>(() => PasswordPolicy.Validate(password));
    }

    [Fact]
    public void 全部相同字符被拒绝()
    {
        Assert.Throws<WeakMasterPasswordException>(() => PasswordPolicy.Validate("aaaaaaaaaaaa"));
    }

    [Theory]
    [InlineData("password")]
    [InlineData("PASSWORD")]
    [InlineData("12345678")]
    [InlineData("Qwerty123")]
    public void 常见弱密码被拒绝_大小写不敏感(string password)
    {
        Assert.Throws<WeakMasterPasswordException>(() => PasswordPolicy.Validate(password));
    }
}
