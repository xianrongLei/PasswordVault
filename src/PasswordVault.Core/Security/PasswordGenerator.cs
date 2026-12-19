using System.Security.Cryptography;

namespace PasswordVault.Core.Security;

/// <summary>
/// 密码生成器（规格书 7.2 编辑窗口的生成按钮）。
/// 使用 CSPRNG（RandomNumberGenerator.GetInt32），保证每个启用字符类至少出现一次。
/// </summary>
public static class PasswordGenerator
{
    private const string Lower = "abcdefghijklmnopqrstuvwxyz";
    private const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Digits = "0123456789";
    private const string Symbols = "!@#$%^&*()-_=+[]{};:,.?";

    /// <summary>易混淆字符（l1IO0）在 avoidAmbiguous 时从所有字符类中剔除。</summary>
    private const string Ambiguous = "l1IO0";

    public const int MinLength = 8;
    public const int MaxLength = 64;
    public const int DefaultLength = 16;

    public static string Generate(
        int length = DefaultLength,
        bool useLower = true,
        bool useUpper = true,
        bool useDigits = true,
        bool useSymbols = true,
        bool avoidAmbiguous = false)
    {
        length = Math.Clamp(length, MinLength, MaxLength);

        var pools = new List<string>();
        if (useLower)
        {
            pools.Add(Filter(Lower));
        }

        if (useUpper)
        {
            pools.Add(Filter(Upper));
        }

        if (useDigits)
        {
            pools.Add(Filter(Digits));
        }

        if (useSymbols)
        {
            pools.Add(Filter(Symbols));
        }

        if (pools.Count == 0)
        {
            pools.Add(Filter(Lower));
        }

        var all = string.Concat(pools);
        var chars = new char[length];

        // 每个启用字符类至少一个（长度不足时优先覆盖前几类）
        var guaranteed = Math.Min(pools.Count, length);
        for (var i = 0; i < guaranteed; i++)
        {
            chars[i] = pools[i][RandomNumberGenerator.GetInt32(pools[i].Length)];
        }

        for (var i = guaranteed; i < length; i++)
        {
            chars[i] = all[RandomNumberGenerator.GetInt32(all.Length)];
        }

        // Fisher-Yates 洗牌，避免“必含字符总在开头”的固定模式
        for (var i = chars.Length - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        return new string(chars);

        string Filter(string pool) => avoidAmbiguous
            ? new string([.. pool.Where(c => !Ambiguous.Contains(c))])
            : pool;
    }
}
