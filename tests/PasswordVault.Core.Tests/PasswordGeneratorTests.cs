using PasswordVault.Core.Security;
using Xunit;

namespace PasswordVault.Core.Tests;

/// <summary>密码生成器：字符类覆盖、长度钳制、易混淆字符排除、随机性（规格书 7.2）。</summary>
public class PasswordGeneratorTests
{
    [Fact]
    public void 默认长度为16()
    {
        Assert.Equal(16, PasswordGenerator.Generate().Length);
    }

    [Fact]
    public void 长度低于最小值时钳制为8()
    {
        Assert.Equal(PasswordGenerator.MinLength, PasswordGenerator.Generate(3).Length);
    }

    [Fact]
    public void 长度高于最大值时钳制为64()
    {
        Assert.Equal(PasswordGenerator.MaxLength, PasswordGenerator.Generate(100).Length);
    }

    [Fact]
    public void 启用的每个字符类至少出现一次()
    {
        for (var i = 0; i < 200; i++)
        {
            var generated = PasswordGenerator.Generate();
            Assert.Contains(generated, char.IsUpper);
            Assert.Contains(generated, char.IsLower);
            Assert.Contains(generated, char.IsDigit);
            Assert.Contains(generated, c => "!@#$%^&*()-_=+[]{};:,.<>?".Contains(c));
        }
    }

    [Fact]
    public void 排除易混淆字符时不含l1IO0()
    {
        for (var i = 0; i < 100; i++)
        {
            var generated = PasswordGenerator.Generate(64, useSymbols: false, avoidAmbiguous: true);
            Assert.DoesNotContain("l1IO0", generated, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void 仅数字类_结果全为数字()
    {
        var generated = PasswordGenerator.Generate(useLower: false, useUpper: false, useSymbols: false);
        Assert.All(generated, static c => Assert.True(char.IsDigit(c), $"非数字字符: {c}"));
    }

    [Fact]
    public void 未启用任何字符类_回退为小写字母()
    {
        var generated = PasswordGenerator.Generate(useLower: false, useUpper: false, useDigits: false, useSymbols: false);
        Assert.All(generated, static c => Assert.True(char.IsLower(c), $"非小写字符: {c}"));
    }

    [Fact]
    public void 连续生成1000次_几乎全部不同()
    {
        var set = new HashSet<string>();
        for (var i = 0; i < 1000; i++)
        {
            set.Add(PasswordGenerator.Generate());
        }

        Assert.True(set.Count >= 995, $"重复过多: {set.Count}/1000");
    }
}
