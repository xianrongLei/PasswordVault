using PasswordVault.Core.Models;
using PasswordVault.Core.Security;

namespace PasswordVault.Core.Interfaces;

/// <summary>
/// 保险库生命周期管理（初始化/解锁/锁定/主密码轮换）。
/// GUI 与 HTTP API 共用同一实例，保证单进程内状态一致（规格书 12.4）。
/// Dispose 等价于锁定并清零内存中的 DEK（程序退出触发锁定，规格书 5.4）。
/// </summary>
public interface IVaultManager : IDisposable
{
    VaultState State { get; }

    /// <summary>从数据库重新判定状态（NotInitialized 或 Locked）。</summary>
    Task RefreshStateAsync(CancellationToken cancellationToken = default);

    /// <summary>首次初始化：设置主密码、生成 DEK、封装密钥，成功后进入 Unlocked。</summary>
    Task InitializeAsync(string masterPassword, CancellationToken cancellationToken = default);

    /// <summary>用主密码解锁；密码错误抛 IncorrectMasterPasswordException。</summary>
    Task UnlockAsync(string masterPassword, CancellationToken cancellationToken = default);

    /// <summary>锁定：清零 DEK，销毁内存中的解密缓存（由上层服务配合）。</summary>
    void Lock();

    /// <summary>修改主密码：重新封装 DEK（不重加密记录），key_version 递增。</summary>
    Task ChangeMasterPasswordAsync(string oldPassword, string newPassword, CancellationToken cancellationToken = default);

    /// <summary>
    /// 取得 DEK 副本用于加解密；锁定状态抛 VaultLockedException。
    /// 调用方必须尽快 Dispose（清零），不得长期持有。
    /// </summary>
    VaultKey AcquireKey();
}
