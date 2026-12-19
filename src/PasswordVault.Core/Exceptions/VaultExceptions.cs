namespace PasswordVault.Core.Exceptions;

/// <summary>保险库业务异常基类。消息不得包含密码、Token 或密钥内容。</summary>
public class VaultException : Exception
{
    public VaultException(string message) : base(message)
    {
    }

    public VaultException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>保险库处于锁定状态，禁止读取秘密。</summary>
public sealed class VaultLockedException : VaultException
{
    public VaultLockedException(string message = "保险库已锁定") : base(message)
    {
    }
}

/// <summary>保险库尚未初始化（未设置主密码）。</summary>
public sealed class VaultNotInitializedException : VaultException
{
    public VaultNotInitializedException(string message = "保险库尚未初始化") : base(message)
    {
    }
}

/// <summary>保险库已初始化，不允许重复设置主密码。</summary>
public sealed class VaultAlreadyInitializedException : VaultException
{
    public VaultAlreadyInitializedException(string message = "保险库已初始化") : base(message)
    {
    }
}

/// <summary>主密码错误（KEK 无法通过 AES-GCM 认证解开 DEK）。</summary>
public sealed class IncorrectMasterPasswordException : VaultException
{
    public IncorrectMasterPasswordException(string message = "主密码不正确") : base(message)
    {
    }
}

/// <summary>数据库中的密钥/密文数据损坏或结构不合法。</summary>
public sealed class VaultCorruptedException : VaultException
{
    public VaultCorruptedException(string message) : base(message)
    {
    }

    public VaultCorruptedException(string message, Exception innerException) : base(message, innerException)
    {
    }
}

/// <summary>主密码不符合强度策略。</summary>
public sealed class WeakMasterPasswordException : VaultException
{
    public WeakMasterPasswordException(string message) : base(message)
    {
    }
}
