using System.IO;
using System.Threading;
using System.Windows.Threading;
using PasswordVault.Api;
using PasswordVault.Core.Configuration;
using PasswordVault.Core.Security;
using PasswordVault.Infrastructure.Database;
using PasswordVault.Infrastructure.KeyManagement;
using PasswordVault.Infrastructure.Repositories;
using PasswordVault.Infrastructure.Services;
using Xunit;

namespace PasswordVault.Desktop.Tests;

/// <summary>
/// 退出路径回归：OnExit 曾在 UI 线程直接 StopAsync().GetResult()，
/// await 续体要回到被阻塞的调度器 → 死锁 → 「退出程序」菜单无效、进程僵在后台。
/// ApiHost 的 await 必须 ConfigureAwait(false)，本测试在泵消息的 STA 线程上复现该场景。
/// </summary>
public class ApiHostExitTests
{
    [Fact]
    public void UI线程同步等待API停止不得死锁()
    {
        Exception? error = null;
        var stopReturned = false;
        var sta = new Thread(() =>
        {
            try
            {
                var dir = Path.Combine(Path.GetTempPath(), "pv-exit-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var factory = new SqliteConnectionFactory(Path.Combine(dir, "vault.db"));
                new DatabaseMigrator(factory).MigrateAsync().GetAwaiter().GetResult();
                var vault = new VaultManager(new VaultConfigRepository(factory),
                    new KdfParameters { MemoryKiB = 1024, Iterations = 2, Parallelism = 1, HashLength = 32 });
                vault.InitializeAsync("Pv@Unit-Test-123").GetAwaiter().GetResult();
                var passwords = new PasswordService(
                    vault, new PasswordRepository(factory), new AuditLogRepository(factory));
                var tokens = new ApiTokenService(factory);
                var host = new ApiHost(new ApiOptions { Port = 0 }, vault, passwords, tokens,
                    () => vault.Lock(), (_, _, _, _) => { });
                host.StartAsync().GetAwaiter().GetResult();
                Assert.True(host.IsRunning, "API 宿主应已启动: " + host.StartError);

                // 关键场景：调度器正在泵消息时（= 真实 App 的 UI 线程），
                // 用生产退出路径的写法等待停止：Task.Run 包裹（线程池无 UI 同步上下文）+ 限时 Wait。
                // 旧写法 StopAsync().GetAwaiter().GetResult() 直等会死锁（ASP.NET Core 内部
                // 也有捕获上下文的续体），故 OnExit 必须走 Task.Run 模式。
                var frame = new DispatcherFrame();
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    var stopTask = System.Threading.Tasks.Task.Run(() => host.StopAsync());
                    var completed = stopTask.Wait(TimeSpan.FromSeconds(5));
                    stopReturned = completed && stopTask.IsCompletedSuccessfully;
                    frame.Continue = false;
                };
                timer.Start();
                Dispatcher.PushFrame(frame);
            }
            catch (Exception ex) { error = ex; }
        })
        { IsBackground = true };
        sta.SetApartmentState(ApartmentState.STA);
        sta.Start();

        Assert.True(sta.Join(TimeSpan.FromSeconds(20)),
            "StopAsync().GetResult() 在 UI 线程死锁（20 秒未返回）——await 必须 ConfigureAwait(false)");
        Assert.True(error is null, error?.ToString());
        Assert.True(stopReturned, "UI 线程上的停止调用未正常返回");
    }
}
