using System.Diagnostics;
using Konscious.Security.Cryptography;
using PasswordVault.Core.Security;
using PasswordVault.Infrastructure.Encryption;

namespace PasswordVault.Security.Tests;

/// <summary>
/// Argon2id 依赖审查测试（规格书 2 要求）：Konscious.Security.Cryptography.Argon2 1.3.1
/// 的输出与 libargon2 参考实现（argon2-cffi 25.1.0）逐字节比对。
/// 测试向量于 2026-12-18 由参考实现生成（secret/salt 见各测试，无 secret/AD）。
/// </summary>
public class Argon2idKdfTests
{
    private static readonly byte[] Salt16 = [.. Enumerable.Range(0, 16).Select(i => (byte)i)];
    private static readonly byte[] Salt32 = [.. Enumerable.Range(0, 32).Select(i => (byte)i)];

    private static readonly KdfParameters Fast = new()
    {
        MemoryKiB = 1024,
        Iterations = 2,
        Parallelism = 1,
        HashLength = 32,
    };

    private static readonly KdfParameters Production = new()
    {
        MemoryKiB = 65_536,
        Iterations = 3,
        Parallelism = 1,
        HashLength = 32,
    };

    [Fact]
    public void 与libargon2参考实现一致_快速参数()
    {
        var kdf = new Argon2idKdf();
        var hash = kdf.DeriveKey("password", Salt16, Fast);

        Assert.Equal(Convert.FromBase64String("X2JnkosPvrDJen2jlQ9TJ5KNdAZ1UawegqCtV7Q/NYM="), hash);
    }

    [Fact]
    public void 与libargon2参考实现一致_生产参数_中文密码()
    {
        var kdf = new Argon2idKdf();
        var hash = kdf.DeriveKey("正确马电池 staples 密码", Salt32, Production);

        Assert.Equal(Convert.FromBase64String("+1xGoTJoALvmG/IcVb8i3dWiq9/CFPuEfNXn8S92zEU="), hash);
    }

    [Fact]
    public void Argon2id与Argon2i和Argon2d区分正确()
    {
        var password = "password"u8.ToArray();
        var expectedI = Convert.FromBase64String("TGVx0pQyJVxONJInC3OzMLxsj5AoLHwXicgOdd8DFL0=");
        var expectedD = Convert.FromBase64String("wGMeULmxogHsne+hxbv9Ka3rO3OVFGvo/NGJ65CONpo=");

        var kdf = new Argon2idKdf();
        var idHash = kdf.DeriveKey("password", Salt16, Fast);
        Assert.NotEqual(idHash, expectedI);
        Assert.NotEqual(idHash, expectedD);

        // Argon2i / Argon2d 各自也必须与参考实现一致，证明库的变体选择没有串型
        using var argon2i = new Argon2i(password)
        {
            Salt = Salt16,
            DegreeOfParallelism = 1,
            Iterations = 2,
            MemorySize = 1024,
        };
        Assert.Equal(expectedI, argon2i.GetBytes(32));

        using var argon2d = new Argon2d(password)
        {
            Salt = Salt16,
            DegreeOfParallelism = 1,
            Iterations = 2,
            MemorySize = 1024,
        };
        Assert.Equal(expectedD, argon2d.GetBytes(32));
    }

    [Fact]
    public void RFC9106第5点3节官方Argon2id向量_含secret与关联数据()
    {
        // RFC 9106 §5.3（原文抄录）：m=32KiB, t=3, p=4, tag=32
        // Password[32]=0x01*, Salt[16]=0x02*, Secret[8]=0x03*, AD[12]=0x04*
        using var argon2 = new Argon2id([.. Enumerable.Repeat((byte)0x01, 32)])
        {
            Salt = [.. Enumerable.Repeat((byte)0x02, 16)],
            KnownSecret = [.. Enumerable.Repeat((byte)0x03, 8)],
            AssociatedData = [.. Enumerable.Repeat((byte)0x04, 12)],
            DegreeOfParallelism = 4,
            Iterations = 3,
            MemorySize = 32,
        };

        var hash = argon2.GetBytes(32);

        Assert.Equal(
            Convert.FromHexString("0D640DF58D78766C08C037A34A8B53C9D01EF0452D75B65EB52520E96B01E659"),
            hash);
    }

    [Fact]
    public void 相同输入产生相同输出()
    {
        var kdf = new Argon2idKdf();
        var a = kdf.DeriveKey("same-password", Salt16, Fast);
        var b = kdf.DeriveKey("same-password", Salt16, Fast);

        Assert.Equal(a, b);
    }

    [Fact]
    public void Salt或参数改变则输出改变()
    {
        var kdf = new Argon2idKdf();
        var baseline = kdf.DeriveKey("password", Salt16, Fast);

        var otherSalt = kdf.DeriveKey("password", Salt32, Fast);
        Assert.NotEqual(baseline, otherSalt);

        // KdfParameters 是可变类，用新实例表达不同参数
        var moreIterations = kdf.DeriveKey("password", Salt16, new KdfParameters
        {
            MemoryKiB = 1024,
            Iterations = 3,
            Parallelism = 1,
            HashLength = 32,
        });
        Assert.NotEqual(baseline, moreIterations);
    }

    [Fact]
    public void 输出长度为32字节()
    {
        var kdf = new Argon2idKdf();
        Assert.Equal(32, kdf.DeriveKey("x", Salt16, Fast).Length);
    }

    [Fact]
    public void 生产参数派生耗时在交互可接受范围()
    {
        var kdf = new Argon2idKdf();
        var sw = Stopwatch.StartNew();
        kdf.DeriveKey("timing-test", Salt32, Production);
        sw.Stop();

        // 64 MiB / 3 次 / 并行 1 应在一两秒级；超过 15 秒说明实现异常
        Assert.True(sw.ElapsedMilliseconds < 15_000, $"生产参数派生耗时 {sw.ElapsedMilliseconds} ms，超出预期");
    }
}
