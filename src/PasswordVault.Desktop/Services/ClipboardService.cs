using System.Threading;
using System.Windows.Threading;
using PasswordVault.Core.Interfaces;
using Serilog;

namespace PasswordVault.Desktop.Services;

/// <summary>
/// WPF 剪贴板实现（规格书 7.4）：复制秘密后启动可取消的清理任务，
/// 默认 N 秒后仅当剪贴板内容仍是本次写入时才清除；
/// 清理失败必须告知用户，不得声称一定已清除。
/// </summary>
public sealed class ClipboardService : IClipboardService, IDisposable
{
    private readonly Action<string> _notify;
    private DispatcherTimer? _clearTimer;
    private string? _pendingSecret;

    /// <param name="notify">状态/气泡提示回调（清理结果必须让用户知道）。</param>
    public ClipboardService(Action<string> notify)
    {
        _notify = notify;
    }

    public void CopySecret(string text, int clearAfterSeconds)
    {
        if (!TrySet(text, "复制密码失败：剪贴板被其他程序占用"))
        {
            return;
        }

        _pendingSecret = text;
        CancelPending();

        if (clearAfterSeconds > 0)
        {
            _clearTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(clearAfterSeconds) };
            _clearTimer.Tick += async (_, _) =>
            {
                _clearTimer?.Stop();
                await TryClearPendingAsync();
            };
            _clearTimer.Start();
        }
    }

    public void CopyText(string text)
    {
        if (TrySet(text, "复制失败：剪贴板被其他程序占用"))
        {
            CancelPending();
            _pendingSecret = null;
        }
    }

    private async Task TryClearPendingAsync()
    {
        if (_pendingSecret is null)
        {
            return;
        }

        try
        {
            // 只有内容仍是本程序写入的才清除，不能覆盖用户后来复制的新内容
            if (System.Windows.Clipboard.ContainsText() &&
                System.Windows.Clipboard.GetText() == _pendingSecret)
            {
                // 用 Clear() 而非写入空字符串：空字符串在部分应用里粘贴表现为“没清”。
                // 剪贴板可能被其他进程瞬时占用，重试几次。
                bool cleared = false;
                for (int attempt = 0; attempt < 3 && !cleared; attempt++)
                {
                    try
                    {
                        System.Windows.Clipboard.Clear();
                        cleared = true;
                    }
                    catch (Exception ex)
                    {
                        Log.Debug(ex, "剪贴板清除第 {Attempt} 次尝试失败", attempt + 1);
                        Thread.Sleep(150);
                    }
                }

                if (cleared)
                {
                    // 当前内容清了，再把 Win+V 历史一并清掉（WinRT 官方接口，
                    // 与历史面板「全部清除」同源；Windows 11 22H2+，低版本降级提示）。
                    bool historyCleared = PasswordVault.WinRT.ClipboardHistory.TryClear();
                    Log.Information("剪贴板中的密码已按时自动清除，系统剪贴板历史清除: {History}", historyCleared ? "成功" : "未执行");
                    if (historyCleared)
                    {
                        _notify("剪贴板及系统剪贴板历史已清除");
                    }
                    else
                    {
                        _notify("剪贴板已清除；系统剪贴板历史未自动清除，可在 Win+V 面板手动删除");
                    }
                }
                else
                {
                    Log.Warning("剪贴板清除多次尝试仍失败");
                    _notify("剪贴板清理失败，请手动清除");
                }
            }
            else
            {
                _notify("剪贴板内容已被替换，无需清除");
            }
        }
        catch (Exception ex)
        {
            // 规格书：清理失败必须让用户知道，不能声称一定已清除
            Log.Warning(ex, "剪贴板清理失败");
            _notify("剪贴板清理失败，请手动清除");
        }
        finally
        {
            _pendingSecret = null;
        }
    }

    /// <summary>
    /// 清除 Windows 剪贴板历史（Win+V）。委托 PasswordVault.WinRT.ClipboardHistory
    /// （IsHistoryEnabled/ClearHistory，Windows 11 22H2+）。不支持或失败返回 false，不抛异常。
    /// </summary>
    public static bool TryClearHistory()
    {
        bool ok = PasswordVault.WinRT.ClipboardHistory.TryClear();
        if (!ok)
        {
            Log.Debug("清除系统剪贴板历史未执行（系统不支持或历史关闭）");
        }

        return ok;
    }

    private static bool TrySet(string text, string failureMessage)
    {
        try
        {
            System.Windows.Clipboard.SetText(text);
            return true;
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "剪贴板写入失败");
            return false;
        }
    }

    private void CancelPending()
    {
        _clearTimer?.Stop();
        _clearTimer = null;
    }

    public void Dispose() => CancelPending();
}
