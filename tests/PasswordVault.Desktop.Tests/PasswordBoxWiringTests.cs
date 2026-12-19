using System.Reflection;
using System.Windows.Controls;
using PasswordVault.Core.Configuration;
using PasswordVault.Desktop.ViewModels;
using Xunit;

namespace PasswordVault.Desktop.Tests;

/// <summary>
/// 控件→ViewModel 接线回归：PasswordBox 不支持 Password 绑定，靠 PasswordChanged
/// 手工同步；XAML 漏挂事件编译与解析都不报错，只有真实输入才暴露
/// （实锤 bug：SetupConfirm 漏挂导致确认密码永远为空，初始化必报“两次输入不一致”）。
/// </summary>
public class PasswordBoxWiringTests
{
    private static readonly BindingFlags Field = BindingFlags.NonPublic | BindingFlags.Instance;

    [Fact]
    public void 初始化向导两个密码框都同步到ViewModel() => TestApp.Run(() =>
    {
        var vm = new MainViewModel(
            new FakeVault(), new FakePasswords(), new FakeImport(),
            new FakeBackup(), new FakeClipboard(), new AppOptions());
        var win = new MainWindow(vm, new PasswordVault.Api.ApiHost(
            new ApiOptions { Enabled = false },
            null!, null!, null!, () => { }, (_, _, _, _) => { }));

        var setup = (PasswordBox)typeof(MainWindow).GetField("SetupPassword", Field)!.GetValue(win)!;
        var confirm = (PasswordBox)typeof(MainWindow).GetField("SetupConfirm", Field)!.GetValue(win)!;

        setup.Password = "Pv@Same-Password-1";
        confirm.Password = "Pv@Same-Password-1";

        Assert.Equal("Pv@Same-Password-1", vm.MasterPasswordInput);
        Assert.Equal("Pv@Same-Password-1", vm.ConfirmPasswordInput);
    });
}
