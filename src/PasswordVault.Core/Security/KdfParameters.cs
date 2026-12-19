using System.Text.Json;
using PasswordVault.Core.Exceptions;

namespace PasswordVault.Core.Security;

/// <summary>
/// Argon2id KDF 参数，明文保存在 vault_config.kdf_parameters（JSON）。
/// 默认值按规格书 5.2：内存 64 MiB 起步、迭代 3、并行度 1、派生 32 字节，允许未来升级。
/// </summary>
public sealed class KdfParameters
{
    public const string AlgorithmName = "Argon2id";

    /// <summary>生产默认参数（64 MiB / 3 次 / 并行 1 / 32 字节）。</summary>
    public static KdfParameters Default { get; } = new()
    {
        MemoryKiB = 65_536,
        Iterations = 3,
        Parallelism = 1,
        HashLength = 32,
    };

    public string Algorithm { get; set; } = AlgorithmName;

    /// <summary>内存成本（KiB）。</summary>
    public int MemoryKiB { get; set; }

    /// <summary>迭代次数（time cost）。</summary>
    public int Iterations { get; set; }

    /// <summary>并行度。</summary>
    public int Parallelism { get; set; }

    /// <summary>派生密钥长度（字节）。</summary>
    public int HashLength { get; set; } = 32;

    public string ToJson() => JsonSerializer.Serialize(this);

    public static KdfParameters FromJson(string json)
    {
        KdfParameters? parameters;
        try
        {
            parameters = JsonSerializer.Deserialize<KdfParameters>(json);
        }
        catch (JsonException ex)
        {
            throw new VaultCorruptedException("KDF 参数无法解析", ex);
        }

        if (parameters is null
            || !string.Equals(parameters.Algorithm, AlgorithmName, StringComparison.OrdinalIgnoreCase))
        {
            throw new VaultCorruptedException("不支持的 KDF 算法，第一版仅支持 Argon2id");
        }

        if (parameters.MemoryKiB is < 1_024 or > 2_000_000
            || parameters.Iterations is < 1 or > 100
            || parameters.Parallelism is < 1 or > 64
            || parameters.HashLength != 32)
        {
            throw new VaultCorruptedException("KDF 参数超出合法范围");
        }

        return parameters;
    }
}
