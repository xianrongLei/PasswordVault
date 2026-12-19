using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using PasswordVault.Core.Exceptions;
using PasswordVault.Core.Interfaces;
using PasswordVault.Core.Models;
using PasswordVault.Core.Security;
using PasswordVault.Infrastructure.Encryption;
using PasswordVault.Infrastructure.Repositories;

namespace PasswordVault.Infrastructure.Services;

/// <summary>
/// .pvb 加密备份容器（规格书 7.7）。
/// 结构：Magic(8) + Version(1) + KdfJsonLen(4) + KdfJson + Salt(16)
///       + WrappedDek(32) + WrapNonce(12) + WrapTag(16)
///       + PayloadNonce(12) + PayloadTag(16) + PayloadLen(8) + Payload。
/// 备份口令独立派生 KEK 封装独立 DEK；Payload 为全部记录的 JSON，
/// 用该 DEK 做 AES-GCM，AAD 绑定整个头部，任何篡改都会被认证发现。
/// </summary>
public sealed class BackupService : IBackupService
{
    private static readonly byte[] Magic = "PVBACKUP"u8.ToArray();
    private const byte FormatVersion = 1;
    private const int SaltLength = 16;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    private readonly IVaultManager _vault;
    private readonly PasswordRepository _repository;
    private readonly PasswordService _passwordService;
    private readonly IAuditLogRepository _audit;
    private readonly Argon2idKdf _kdf = new();
    private readonly KdfParameters _backupKdf;

    public BackupService(
        IVaultManager vault,
        PasswordRepository repository,
        PasswordService passwordService,
        IAuditLogRepository audit,
        KdfParameters? backupKdf = null)
    {
        _vault = vault;
        _repository = repository;
        _passwordService = passwordService;
        _audit = audit;
        _backupKdf = backupKdf ?? KdfParameters.Default;
    }

    private sealed class BackupPayload
    {
        public int BackupVersion { get; set; } = FormatVersion;

        public long CreatedAt { get; set; }

        public int VaultKeyVersion { get; set; }

        public List<PasswordRecord> Records { get; set; } = [];
    }

    public async Task<BackupResult> CreateBackupAsync(
        string filePath, string backupPassword, CancellationToken ct = default)
    {
        if (_vault.State != VaultState.Unlocked)
        {
            throw new VaultLockedException("保险库未解锁，无法备份");
        }

        PasswordPolicy.Validate(backupPassword, "备份口令");

        // 读出并解密全部记录（备份保存明文记录，由备份口令独立保护）
        var rows = await _repository.GetAllAsync(ct).ConfigureAwait(false);
        var payload = new BackupPayload();
        using (var key = _vault.AcquireKey())
        {
            payload.VaultKeyVersion = key.KeyVersion;
            foreach (var row in rows)
            {
                payload.Records.Add(RecordCipher.Decrypt(key.Key, row)
                    ?? throw new VaultCorruptedException($"记录 {row.Id} 解密失败，无法备份"));
            }
        }

        payload.CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, JsonOptions);

        // 备份口令 → KEK → 封装独立 DEK
        var kdfParameters = _backupKdf;
        var salt = RandomNumberGenerator.GetBytes(SaltLength);
        var dek = RandomNumberGenerator.GetBytes(32);
        var kek = _kdf.DeriveKey(backupPassword, salt, kdfParameters);
        try
        {
            var (wrapped, wrapNonce, wrapTag) = KeyProtector.Wrap(kek, FormatVersion, dek);
            var kdfJson = kdfParameters.ToJson();

            // 头部（Payload 的 AAD）
            using var header = new MemoryStream();
            header.Write(Magic);
            header.WriteByte(FormatVersion);
            var kdfJsonBytes = Encoding.UTF8.GetBytes(kdfJson);
            Span<byte> lenBuf = stackalloc byte[4];
            BinaryPrimitives.WriteInt32LittleEndian(lenBuf, kdfJsonBytes.Length);
            header.Write(lenBuf);
            header.Write(kdfJsonBytes);
            header.Write(salt);
            header.Write(wrapped);
            header.Write(wrapNonce);
            header.Write(wrapTag);
            var headerBytes = header.ToArray();

            var (payloadNonce, ciphertext, payloadTag) =
                AesGcmCipher.Encrypt(dek, payloadBytes, headerBytes);

            using var file = new FileStream(
                filePath, FileMode.Create, FileAccess.Write, FileShare.None);
            file.Write(headerBytes);
            file.Write(payloadNonce);
            file.Write(payloadTag);
            Span<byte> payloadLen = stackalloc byte[8];
            BinaryPrimitives.WriteInt64LittleEndian(payloadLen, ciphertext.LongLength);
            file.Write(payloadLen);
            file.Write(ciphertext);

            await _audit.InsertAsync("core", "backup", null, "success", ct).ConfigureAwait(false);
            return new BackupResult(payload.Records.Count, file.Length);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
            CryptographicOperations.ZeroMemory(dek);
        }
    }

    public async Task<RestoreResult> RestoreBackupAsync(
        string filePath, string backupPassword, RestoreMode mode, CancellationToken ct = default)
    {
        if (_vault.State != VaultState.Unlocked)
        {
            throw new VaultLockedException("保险库未解锁，无法恢复");
        }

        var bytes = await File.ReadAllBytesAsync(filePath, ct).ConfigureAwait(false);
        var payloadBytes = ParseContainer(bytes, backupPassword);

        BackupPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<BackupPayload>(payloadBytes, JsonOptions);
        }
        catch (JsonException)
        {
            payload = null;
        }

        if (payload is null || payload.BackupVersion != FormatVersion)
        {
            throw new VaultCorruptedException("备份内容解析失败或版本不受支持");
        }

        var existingIds = await _repository.GetAllIdsAsync(ct).ConfigureAwait(false);
        var toInsert = new List<Database.Entities.PasswordEntity>();
        var skipped = 0;
        using (var key = _vault.AcquireKey())
        {
            foreach (var record in payload.Records)
            {
                if (record.Title.Length == 0 || record.Password.Length == 0)
                {
                    skipped++;
                    continue;
                }

                if (mode == RestoreMode.MergeSkipExisting && existingIds.Contains(record.Id))
                {
                    skipped++;
                    continue;
                }

                toInsert.Add(RecordCipher.Encrypt(key.Key, record));
            }
        }

        try
        {
            if (mode == RestoreMode.ReplaceAll)
            {
                await _repository.DeleteAllAsync(ct).ConfigureAwait(false);
            }

            var imported = await _repository.InsertManyAsync(toInsert, ct).ConfigureAwait(false);
            _passwordService.InvalidateIndex();
            await _audit.InsertAsync("core", "restore", null, "success", ct).ConfigureAwait(false);
            return new RestoreResult(imported, skipped, bytes.LongLength);
        }
        catch
        {
            await _audit.InsertAsync("core", "restore", null, "failure", ct).ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>校验容器并解密 Payload，返回明文记录 JSON。</summary>
    private byte[] ParseContainer(byte[] file, string backupPassword)
    {
        var offset = 0;
        static Span<byte> Take(byte[] f, ref int off, int n)
        {
            if (off + n > f.Length)
            {
                throw new VaultCorruptedException("备份文件不完整");
            }

            var slice = f.AsSpan(off, n);
            off += n;
            return slice;
        }

        if (!Take(file, ref offset, Magic.Length).SequenceEqual(Magic))
        {
            throw new VaultCorruptedException("不是 PasswordVault 备份文件");
        }

        var version = Take(file, ref offset, 1)[0];
        if (version != FormatVersion)
        {
            throw new VaultCorruptedException($"备份格式版本不受支持: {version}");
        }

        var kdfLen = BinaryPrimitives.ReadInt32LittleEndian(Take(file, ref offset, 4));
        if (kdfLen is <= 0 or > 4096)
        {
            throw new VaultCorruptedException("KDF 参数长度异常");
        }

        var kdfJson = Encoding.UTF8.GetString(Take(file, ref offset, kdfLen));
        var salt = Take(file, ref offset, SaltLength).ToArray();
        var wrapped = Take(file, ref offset, 32).ToArray();
        var wrapNonce = Take(file, ref offset, 12).ToArray();
        var wrapTag = Take(file, ref offset, 16).ToArray();
        var payloadNonce = Take(file, ref offset, 12).ToArray();
        var payloadTag = Take(file, ref offset, 16).ToArray();
        var payloadLen = BinaryPrimitives.ReadInt64LittleEndian(Take(file, ref offset, 8));
        if (payloadLen is < 0 or > int.MaxValue)
        {
            throw new VaultCorruptedException("备份数据长度异常");
        }

        var payloadCipher = Take(file, ref offset, (int)payloadLen).ToArray();
        if (offset != file.Length)
        {
            throw new VaultCorruptedException("备份文件尾部有多余数据");
        }

        var headerLength = (int)(offset - payloadLen - 36); // 回推头部：payload + nonce/tag/len 之外
        var headerBytes = file.AsSpan(0, headerLength);

        KdfParameters kdfParameters;
        try
        {
            kdfParameters = KdfParameters.FromJson(kdfJson);
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new VaultCorruptedException("KDF 参数损坏", ex);
        }

        var kek = _kdf.DeriveKey(backupPassword, salt, kdfParameters);
        try
        {
            var dek = KeyProtector.Unwrap(kek, FormatVersion, wrapped, wrapNonce, wrapTag);
            if (dek is null)
            {
                throw new IncorrectMasterPasswordException("备份口令错误");
            }

            try
            {
                if (!AesGcmCipher.TryDecrypt(dek, payloadNonce, payloadCipher, payloadTag,
                        out var plaintext, headerBytes))
                {
                    throw new VaultCorruptedException("备份文件已损坏或被篡改");
                }

                return plaintext;
            }
            finally
            {
                CryptographicOperations.ZeroMemory(dek);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }
}
