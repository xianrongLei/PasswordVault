using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;
using PasswordVault.Core.Security;

namespace PasswordVault.Infrastructure.Encryption;

/// <summary>
/// Argon2id 主密码派生（Konscious.Security.Cryptography.Argon2 1.3.1）。
/// 依赖审查：输出与 libargon2 参考实现逐字节一致（见 Argon2idKdfTests 标准向量），
/// 并与 Argon2i / Argon2d 输出区分正确。
/// </summary>
public sealed class Argon2idKdf
{
    /// <summary>
    /// 派生密钥。UTF-8 编码主密码（支持中文密码），派生完成后立即清零密码字节。
    /// </summary>
    public byte[] DeriveKey(string masterPassword, byte[] salt, KdfParameters parameters)
    {
        var passwordBytes = Encoding.UTF8.GetBytes(masterPassword);
        try
        {
            using var argon2 = new Argon2id(passwordBytes);
            argon2.Salt = salt;
            argon2.DegreeOfParallelism = parameters.Parallelism;
            argon2.Iterations = parameters.Iterations;
            argon2.MemorySize = parameters.MemoryKiB;
            return argon2.GetBytes(parameters.HashLength);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(passwordBytes);
        }
    }
}
