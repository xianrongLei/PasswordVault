using System.Security.Cryptography;

namespace PasswordVault.Core.Security;

/// <summary>
/// 内存中 DEK 的句柄。调用方用完必须 Dispose（内部会清零密钥字节），
/// 以缩短秘密在托管内存中的生命周期（规格书 5.4）。
/// </summary>
public sealed class VaultKey : IDisposable
{
    /// <summary>DEK 字节。Dispose 后将被清零，不得继续使用。</summary>
    public byte[] Key { get; }

    /// <summary>对应的密钥版本（vault_config.key_version）。</summary>
    public int KeyVersion { get; }

    public VaultKey(byte[] key, int keyVersion)
    {
        Key = key;
        KeyVersion = keyVersion;
    }

    public void Dispose() => CryptographicOperations.ZeroMemory(Key);
}
