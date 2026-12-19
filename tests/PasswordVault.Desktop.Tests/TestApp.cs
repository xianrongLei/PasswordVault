using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Xunit;

// WPF 的 Application 是全 AppDomain 单例，xunit 默认跨类并行会撞车
// （“不能在同一 AppDomain 中创建多个 Application 实例”），GUI 测试必须串行。
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace PasswordVault.Desktop.Tests;

/// <summary>
/// GUI 测试共享的专用 STA UI 线程：Application 全 AppDomain 唯一，且
/// TaskbarIcon 等控件对 Application 有线程亲和检查——所有需要 Application 的
/// 测试体必须 Marshal 到同一个 UI 线程执行（TestApp.Run），异常经 Invoke 回传。
/// </summary>
internal static class TestApp
{
    private static readonly object Gate = new();
    private static Dispatcher? _dispatcher;

    internal static void Run(Action work)
    {
        EnsureUiThread();
        _dispatcher!.Invoke(work, DispatcherPriority.Send);
    }

    private static void EnsureUiThread()
    {
        if (_dispatcher is not null)
        {
            return;
        }

        lock (Gate)
        {
            if (_dispatcher is not null)
            {
                return;
            }

            var started = new ManualResetEventSlim(false);
            var ui = new Thread(() =>
            {
                _ = new Application();
                Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/PasswordVault;component/Themes/Theme.Light.xaml"),
                });
                Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/PasswordVault;component/Themes/Controls.xaml"),
                });
                Application.Current.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/PasswordVault;component/Strings/Strings.zh.xaml"),
                });
                _dispatcher = Dispatcher.CurrentDispatcher;
                started.Set();
                Dispatcher.Run();
            })
            { IsBackground = true, Name = "PasswordVault.TestUI" };
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            started.Wait(TimeSpan.FromSeconds(5));
            SpinWait.SpinUntil(() => _dispatcher is not null, TimeSpan.FromSeconds(5));
        }
    }
}
