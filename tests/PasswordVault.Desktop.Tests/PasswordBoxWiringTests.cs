using System.Reflection;
using System.Windows;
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

    [Fact]
    public void 修改主密码对话框读取三个密码框并校验一致性() => TestApp.Run(() =>
    {
        var win = new MasterPasswordChangeWindow();

        var oldBox = (PasswordBox)typeof(MasterPasswordChangeWindow).GetField("OldBox", Field)!.GetValue(win)!;
        var newBox = (PasswordBox)typeof(MasterPasswordChangeWindow).GetField("NewBox", Field)!.GetValue(win)!;
        var confirm = (PasswordBox)typeof(MasterPasswordChangeWindow).GetField("ConfirmBox", Field)!.GetValue(win)!;
        var error = (TextBlock)typeof(MasterPasswordChangeWindow).GetField("ChangeError", Field)!.GetValue(win)!;

        oldBox.Password = "Pv@Old-Password-1";
        newBox.Password = "Pv@New-Password-1";
        confirm.Password = "Pv@New-Password-2";

        Assert.Equal("Pv@Old-Password-1", win.OldPasswordInput);
        Assert.Equal("Pv@New-Password-1", win.NewPasswordInput);

        // 两次不一致：报红字、不放行（DialogResult 保持未设置）
        typeof(MasterPasswordChangeWindow)
            .GetMethod("Ok_Click", Field)!
            .Invoke(win, new object[] { win, new RoutedEventArgs() });
        Assert.False(string.IsNullOrEmpty(error.Text));

        confirm.Password = "Pv@New-Password-1";
        // ShowDialog 未真实弹出，放行分支里 DialogResult=true 抛 InvalidOperationException
        // （反射包装为 TargetInvocationException）——说明已通过全部前置校验走到放行。
        var ex = Assert.Throws<TargetInvocationException>(() =>
            typeof(MasterPasswordChangeWindow)
                .GetMethod("Ok_Click", Field)!
                .Invoke(win, new object[] { win, new RoutedEventArgs() }));
        Assert.IsType<InvalidOperationException>(ex.InnerException);
    });
}
