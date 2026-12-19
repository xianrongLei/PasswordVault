using PasswordVault.Core.Exceptions;

namespace PasswordVault.Core.Security;

/// <summary>
/// 主密码强度策略（规格书 5.6：禁止空密码和明显弱密码）。
/// 第一版做基础校验，首次设置向导（阶段 4）可在此基础上叠加更多规则。
/// </summary>
public static class PasswordPolicy
{
    public const int MinLength = 8;

    private static readonly string[] CommonWeakPasswords =
    [
        "password", "password1", "passw0rd", "12345678", "123456789",
        "1234567890", "qwertyui", "qwerty123", "abc12345", "11111111",
        "iloveyou", "admin123", "letmein1", "1q2w3e4r",
    ];

    /// <param name="label">错误文案中的口令名称（主密码/备份口令）。</param>
    public static void Validate(string? password, string label = "主密码")
    {
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new WeakMasterPasswordException($"{label}不能为空");
        }

        if (password.Length < MinLength)
        {
            throw new WeakMasterPasswordException($"{label}至少需要 {MinLength} 位");
        }

        if (password.All(c => c == password[0]))
        {
            throw new WeakMasterPasswordException($"{label}不能全部使用相同字符");
        }

        if (Array.IndexOf(CommonWeakPasswords, password.ToLowerInvariant()) >= 0)
        {
            throw new WeakMasterPasswordException($"{label}过于常见，请更换");
        }
    }
}
