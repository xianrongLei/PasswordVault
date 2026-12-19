using PasswordVault.Core.Configuration;
using PasswordVault.Core.Interfaces;
using PasswordVault.Core.Models;
using PasswordVault.Desktop.ViewModels;
using Xunit;

namespace PasswordVault.Desktop.Tests;

/// <summary>
/// XAML 解析冒烟测试：所有窗口在合并主题字典后必须能成功实例化。
/// 背景：XAML 错误（如把 DynamicResource 误写成 "{}{...}" 字面量）编译期不报错，
/// 只在窗口打开那一刻抛 XamlParseException 直接崩进程——必须由测试兜住。
/// 全部窗口在共享 UI 线程（TestApp）上实例化，满足 Application/TaskbarIcon 线程亲和。
/// </summary>
public class WindowXamlParseTests
{
    [Fact]
    public void 所有窗口XAML可解析_含主题字典() => TestApp.Run(() =>
    {
        var vm = new MainViewModel(
            new FakeVault(), new FakePasswords(), new FakeImport(),
            new FakeBackup(), new FakeClipboard(), new AppOptions());

        _ = new SettingsWindow(vm);
        _ = new RecordEditWindow(new RecordEditViewModel());
        _ = new QuickSearchWindow(vm, _ => Task.CompletedTask);
        _ = new PasswordPromptWindow("备份口令", true, true);
        _ = new ImportPreviewWindow(new ImportPreview { SourceFormat = "CSV" });
        _ = new TokenCreateWindow();
        _ = new MasterPasswordChangeWindow();
        _ = new MainWindow(vm, new PasswordVault.Api.ApiHost(
            new ApiOptions { Enabled = false },
            null!, null!, null!, () => { }, (_, _, _, _) => { }));
    });
}
