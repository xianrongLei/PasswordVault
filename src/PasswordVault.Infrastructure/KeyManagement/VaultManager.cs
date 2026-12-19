using System.Security.Cryptography;
using PasswordVault.Core.Exceptions;
using PasswordVault.Core.Interfaces;
using PasswordVault.Core.Models;
using PasswordVault.Core.Security;
using PasswordVault.Infrastructure.Database.Entities;
using PasswordVault.Infrastructure.Encryption;
using PasswordVault.Infrastructure.Repositories;

namespace PasswordVault.Infrastructure.KeyManagement;

/// <summary>
/// 保险库生命周期管理（规格书 5.3 解锁 / 5.4 锁定 / 5.5 修改主密码 / 5.6 初始化）。
/// GUI 与 HTTP API 共用同一实例；状态转换以 lock 串行化（规格书 12.4）。
/// </summary>
public sealed class VaultManager : IVaultManager, IDisposable
{
    private const int SaltSize = 32;

    private readonly IVaultConfigRepository _repository;
    private readonly Argon2idKdf _kdf = new();
    private readonly KdfParameters _kdfParameters;
    private readonly object _gate = new();

    private byte[]? _dek;
    private long _keyVersion;
    private VaultState _state = VaultState.NotInitialized;

    /// <param name="kdfParameters">仅测试可注入低参数加速；生产使用规格书默认值。</param>
    public VaultManager(IVaultConfigRepository repository, KdfParameters? kdfParameters = null)
    {
        _repository = repository;
        _kdfParameters = kdfParameters ?? KdfParameters.Default;
    }

    public VaultState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public async Task RefreshStateAsync(CancellationToken cancellationToken = default)
    {
        var config = await _repository.GetAsync(cancellationToken);
        lock (_gate)
        {
            _state = _dek is not null
                ? VaultState.Unlocked
                : config is null ? VaultState.NotInitialized : VaultState.Locked;
        }
    }

    public async Task InitializeAsync(string masterPassword, CancellationToken cancellationToken = default)
    {
        PasswordPolicy.Validate(masterPassword);

        var existing = await _repository.GetAsync(cancellationToken);
        if (existing is not null)
        {
            throw new VaultAlreadyInitializedException("保险库已初始化，不能重复设置主密码");
        }

        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var dek = RandomNumberGenerator.GetBytes(AesGcmCipher.KeySize);
        var kek = _kdf.DeriveKey(masterPassword, salt, _kdfParameters);
        try
        {
            var (wrapped, nonce, tag) = KeyProtector.Wrap(kek, 1, dek);
            var entity = new VaultConfigEntity
            {
                Salt = salt,
                KdfAlgorithm = KdfParameters.AlgorithmName,
                KdfParameters = _kdfParameters.ToJson(),
                WrappedDek = wrapped,
                DekNonce = nonce,
                DekTag = tag,
                KeyVersion = 1,
                CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            };
            await _repository.InsertAsync(entity, cancellationToken);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }

        lock (_gate)
        {
            _dek = dek;
            _keyVersion = 1;
            _state = VaultState.Unlocked;
        }
    }

    public async Task UnlockAsync(string masterPassword, CancellationToken cancellationToken = default)
    {
        var config = await _repository.GetAsync(cancellationToken)
            ?? throw new VaultNotInitializedException();

        var parameters = KdfParameters.FromJson(config.KdfParameters);
        var kek = _kdf.DeriveKey(masterPassword, config.Salt, parameters);
        try
        {
            var dek = KeyProtector.Unwrap(kek, config.KeyVersion, config.WrappedDek, config.DekNonce, config.DekTag)
                ?? throw new IncorrectMasterPasswordException("主密码不正确或密钥数据已损坏");

            lock (_gate)
            {
                CryptographicOperations.ZeroMemory(_dek);
                _dek = dek;
                _keyVersion = config.KeyVersion;
                _state = VaultState.Unlocked;
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(kek);
        }
    }

    public void Lock()
    {
        lock (_gate)
        {
            CryptographicOperations.ZeroMemory(_dek);
            _dek = null;
            _keyVersion = 0;
            if (_state != VaultState.NotInitialized)
            {
                _state = VaultState.Locked;
            }
        }
    }

    public async Task ChangeMasterPasswordAsync(
        string oldPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        PasswordPolicy.Validate(newPassword);

        var config = await _repository.GetAsync(cancellationToken)
            ?? throw new VaultNotInitializedException();
        var parameters = KdfParameters.FromJson(config.KdfParameters);

        // 1. 验证旧主密码并解出 DEK
        var oldKek = _kdf.DeriveKey(oldPassword, config.Salt, parameters);
        byte[] dek;
        try
        {
            dek = KeyProtector.Unwrap(oldKek, config.KeyVersion, config.WrappedDek, config.DekNonce, config.DekTag)
                ?? throw new IncorrectMasterPasswordException("旧主密码不正确");
        }
        finally
        {
            CryptographicOperations.ZeroMemory(oldKek);
        }

        try
        {
            // 2. 新 Salt + 新 KEK 重新封装 DEK（DEK 不变，无需重加密记录，规格书 5.5）
            var newSalt = RandomNumberGenerator.GetBytes(SaltSize);
            var newVersion = config.KeyVersion + 1;

            var newKek = _kdf.DeriveKey(newPassword, newSalt, parameters);
            byte[] wrapped, nonce, tag;
            try
            {
                (wrapped, nonce, tag) = KeyProtector.Wrap(newKek, newVersion, dek);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(newKek);
            }

            var updated = new VaultConfigEntity
            {
                Salt = newSalt,
                KdfAlgorithm = KdfParameters.AlgorithmName,
                KdfParameters = parameters.ToJson(),
                WrappedDek = wrapped,
                DekNonce = nonce,
                DekTag = tag,
                KeyVersion = newVersion,
                CreatedAt = config.CreatedAt,
            };

            var applied = await _repository.UpdateRekeyAsync(updated, config.KeyVersion, cancellationToken);
            if (!applied)
            {
                throw new VaultException("密钥轮换冲突：vault_config 已被其他入口修改，请重试");
            }

            lock (_gate)
            {
                CryptographicOperations.ZeroMemory(_dek);
                _dek = dek;
                _keyVersion = newVersion;
                _state = VaultState.Unlocked;
            }
        }
        catch
        {
            CryptographicOperations.ZeroMemory(dek);
            throw;
        }
    }

    public VaultKey AcquireKey()
    {
        lock (_gate)
        {
            if (_state != VaultState.Unlocked || _dek is null)
            {
                throw new VaultLockedException();
            }

            return new VaultKey((byte[])_dek.Clone(), (int)_keyVersion);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            CryptographicOperations.ZeroMemory(_dek);
            _dek = null;
            _state = VaultState.Locked;
        }
    }
}
