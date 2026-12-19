namespace PasswordVault.Core.Interfaces;

/// <summary>
/// 剪贴板抽象（规格书 7.4）。GUI 实现负责写入 Windows 剪贴板与定时清理；
/// 业务层只声明“复制秘密，N 秒后尝试清除”。
/// </summary>
public interface IClipboardService
{
    /// <summary>复制秘密并安排清理任务：仅当剪贴板内容仍是本次写入时才清除。</summary>
    void CopySecret(string text, int clearAfterSeconds);

    /// <summary>复制普通文本（用户名、网址），不安排自动清除。</summary>
    void CopyText(string text);
}
