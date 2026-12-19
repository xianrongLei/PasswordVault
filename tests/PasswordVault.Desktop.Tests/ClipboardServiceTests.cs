using System.Threading;
using System.Windows.Threading;
using PasswordVault.Desktop.Services;
using Xunit;

namespace PasswordVault.Desktop.Tests;

/// <summary>剪贴板自动清除（规格书 7.4）：真实 WPF 剪贴板 STA 实测。</summary>
public class ClipboardServiceTests
{
    [Fact]
    public void 复制秘密N秒后自动清除()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var secret = "PvTest-" + Guid.NewGuid().ToString("N");
                System.Windows.Clipboard.SetText(secret);
                Assert.Equal(secret, System.Windows.Clipboard.GetText());

                var notes = new List<string>();
                using var svc = new ClipboardService(notes.Add);
                svc.CopySecret(secret, 1);

                // 泵 2.2 秒消息循环，让 DispatcherTimer 到点
                var frame = new DispatcherFrame();
                var pump = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
                pump.Tick += (_, _) =>
                {
                    pump.Stop();
                    frame.Continue = false;
                };
                pump.Start();
                Dispatcher.PushFrame(frame);

                var after = System.Windows.Clipboard.ContainsText()
                    ? System.Windows.Clipboard.GetText()
                    : string.Empty;
                Assert.True(
                    after.Length == 0,
                    $"剪贴板未清除: notes=[{string.Join(";", notes)}] after={after}");
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.True(error is null, error?.ToString());
    }

    [Fact]
    public void 内容已被替换时不强行清除()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var secret = "PvOld-" + Guid.NewGuid().ToString("N");
                var svc = new ClipboardService(_ => { });
                svc.CopySecret(secret, 1);

                // 模拟用户随后复制了新内容
                var newer = "PvNew-" + Guid.NewGuid().ToString("N");
                System.Windows.Clipboard.SetText(newer);

                var frame = new DispatcherFrame();
                var pump = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2200) };
                pump.Tick += (_, _) =>
                {
                    pump.Stop();
                    frame.Continue = false;
                };
                pump.Start();
                Dispatcher.PushFrame(frame);
                svc.Dispose();

                Assert.Equal(newer, System.Windows.Clipboard.GetText());
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.True(error is null, error?.ToString());
    }

    [Fact]
    public void 清除系统剪贴板历史WinV()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                // 先制造一条历史（历史开启时）
                System.Windows.Clipboard.SetText("hist-" + Guid.NewGuid().ToString("N"));

                // Windows 11 22H2+ 才有历史清除 API；低版本应优雅返回 false 而非抛异常。
                // 剪贴板是系统级共享资源，偶发被其它进程占用导致瞬时失败——重试消化竞争，
                // 但保留"最终必须成功"的断言，不放宽要求。
                bool ok = false;
                for (var attempt = 0; attempt < 6 && !ok; attempt++)
                {
                    ok = ClipboardService.TryClearHistory();
                    if (!ok && PasswordVault.WinRT.ClipboardHistory.IsOsSupported())
                    {
                        Thread.Sleep(250);
                    }
                }

                Assert.True(
                    ok || !PasswordVault.WinRT.ClipboardHistory.IsOsSupported(),
                    "TryClearHistory 在未抛异常的情况下应成功（本机 OS 支持历史清除 API）");
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.True(error is null, error?.ToString());
    }
}
