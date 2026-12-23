using Xunit;

namespace PasswordVault.Desktop.Tests;

public class GlobalHotkeyServiceTests
{
    [Theory]
    [InlineData("Code", true)]           // VS Code：Ctrl+Shift+P 命令面板
    [InlineData("code", true)]           // 进程名大小写不敏感
    [InlineData("Cursor", true)]
    [InlineData("chrome", true)]         // Ctrl+Shift+P 隐身窗口
    [InlineData("msedge", true)]
    [InlineData("WindowsTerminal", true)]
    [InlineData("explorer", false)]      // 桌面/资源管理器：PasswordVault 应正常触发
    [InlineData("Taskmgr", false)]
    [InlineData("Hermes", false)]
    public void 已知快捷键使用者让键_其余场景PasswordVault响应(string processName, bool shouldYield)
    {
        Assert.Equal(shouldYield, GlobalHotkeyService.IsKnownShortcutOwner(processName));
    }

    [Fact]
    public void 钩子启停幂等()
    {
        var service = new GlobalHotkeyService();
        Assert.False(service.IsActive);

        using (service)
        {
            service.Start(System.Windows.Application.Current?.Dispatcher ??
                          System.Windows.Threading.Dispatcher.CurrentDispatcher);
            Assert.True(service.IsActive);

            service.Start(System.Windows.Threading.Dispatcher.CurrentDispatcher); // 重复启动无害
            Assert.True(service.IsActive);

            service.Stop();
            Assert.False(service.IsActive);

            service.Stop(); // 重复停止无害
            Assert.False(service.IsActive);
        }
    }
}
