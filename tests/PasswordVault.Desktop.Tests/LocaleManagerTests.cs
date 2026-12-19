using System;
using System.Linq;
using System.Windows;
using PasswordVault.Desktop;
using Xunit;

namespace PasswordVault.Desktop.Tests;

public class LocaleManagerTests
{
    [Fact]
    public void 双语字典键集必须一致且非空() => TestApp.Run(() =>
    {
        var zh = new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/PasswordVault;component/Strings/Strings.zh.xaml"),
        };
        var en = new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/PasswordVault;component/Strings/Strings.en.xaml"),
        };

        var zhKeys = zh.Keys.Cast<string>().OrderBy(k => k, StringComparer.Ordinal).ToList();
        var enKeys = en.Keys.Cast<string>().OrderBy(k => k, StringComparer.Ordinal).ToList();

        Assert.NotEmpty(zhKeys);
        Assert.Equal(zhKeys, enKeys);
        foreach (var key in zhKeys)
        {
            Assert.False(string.IsNullOrWhiteSpace((string)zh[key]!));
            Assert.False(string.IsNullOrWhiteSpace((string)en[key]!));
        }
    });

    [Fact]
    public void 切换英文后取英文_切回中文恢复() => TestApp.Run(() =>
    {
        try
        {
            LocaleManager.Apply("en");
            Assert.True(LocaleManager.IsEnglish);
            Assert.Equal("OK", LocaleManager.T("Str045"));

            LocaleManager.Apply("zh");
            Assert.False(LocaleManager.IsEnglish);
            Assert.Equal("确定", LocaleManager.T("Str045"));
        }
        finally
        {
            LocaleManager.Apply("system");
        }
    });

    [Fact]
    public void 未知语言值回退system()
    {
        Assert.Equal("system", LocaleManager.Parse("fr"));
        Assert.Equal("system", LocaleManager.Parse(null));
        Assert.Equal("en", LocaleManager.Parse(" EN "));
        Assert.Equal("zh", LocaleManager.Parse("zh"));
    }
}
