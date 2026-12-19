using Windows.ApplicationModel.DataTransfer;

namespace PasswordVault.WinRT;

/// <summary>
/// Windows 剪贴板历史（Win+V）操作。使用 WinRT Clipboard 的历史接口
/// （IsHistoryEnabled / ClearHistory，Windows 11 22H2+，OS build 22621）。
/// 更低系统返回 false（调用方降级为“仅清当前内容并提示手动清历史”）。
/// </summary>
public static class ClipboardHistory
{
    /// <summary>历史清除 API 所需的最低 Windows 内部版本（11 22H2 = 22621）。</summary>
    public const int MinOsBuild = 22621;

    public static bool IsOsSupported()
    {
        try
        {
            return Environment.OSVersion.Version.Build >= MinOsBuild;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>清除全部剪贴板历史条目。不支持/失败返回 false，不抛异常。</summary>
    public static bool TryClear()
    {
        try
        {
            if (!IsOsSupported() || !Clipboard.IsHistoryEnabled())
            {
                return false;
            }

            Clipboard.ClearHistory();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
