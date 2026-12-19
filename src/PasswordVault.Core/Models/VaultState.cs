namespace PasswordVault.Core.Models;

/// <summary>保险库运行状态（规格书 11.2）。GUI 与 HTTP API 共享同一状态源。</summary>
public enum VaultState
{
    /// <summary>尚未设置主密码（首次启动）。</summary>
    NotInitialized,

    /// <summary>已初始化但当前锁定，禁止读取任何秘密。</summary>
    Locked,

    /// <summary>已解锁，DEK 在受控内存中。</summary>
    Unlocked,
}
