using System.Windows;
using System.Windows.Controls;
using PasswordVault.Core.Configuration;
using PasswordVault.Core.Interfaces;
using PasswordVault.Desktop.ViewModels;
using PasswordVault.Infrastructure.Configuration;
using PasswordVault.Infrastructure.Startup;
using Serilog;

namespace PasswordVault.Desktop;

/// <summary>设置窗口（规格书 7.6 / 12.2）：自动锁定档位、锁屏锁定、剪贴板、自启动、API 端口。</summary>
public partial class SettingsWindow : Window
{
    private static readonly (string Label, int Minutes)[] AutoLockPresets =
    [
        ("5 分钟", 5), ("10 分钟", 10), ("15 分钟", 15),
        ("30 分钟", 30), ("60 分钟", 60), ("永不锁定", 0),
    ];

    private readonly MainViewModel _vm;
    private bool _loading = true;
    private readonly string _initialTheme;

    private static readonly string[] ThemeKeys = ["system", "light", "dark"];

    public SettingsWindow(MainViewModel vm)
    {
        _vm = vm;
        InitializeComponent();
        ThemeManager.StyleWindow(this);

        foreach (var (label, _) in AutoLockPresets)
        {
            AutoLockCombo.Items.Add(label);
        }

        var options = vm.Options;
        AutoLockCombo.SelectedIndex = Math.Max(
            0,
            Array.FindIndex(AutoLockPresets, p => p.Minutes == options.Vault.AutoLockMinutes));
        LockOnSessionLockCheck.IsChecked = options.Vault.LockOnSessionLock;
        ClipboardSecondsBox.Text = options.Clipboard.ClearAfterSeconds.ToString();
        AutostartCheck.IsChecked = options.Startup.Autostart;
        ApiPortBox.Text = options.Api.Port.ToString();

        // 主题选择（即时预览；取消则还原，保存才写入配置）
        _initialTheme = options.Ui.Theme;
        ThemeCombo.Items.Add("跟随系统");
        ThemeCombo.Items.Add("浅色");
        ThemeCombo.Items.Add("深色");
        ThemeCombo.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeKeys, _initialTheme));
        Closed += (_, _) =>
        {
            if (DialogResult != true)
            {
                var original = ThemeManager.Parse(_initialTheme);
                if (original != ThemeManager.Mode)
                {
                    ThemeManager.Apply(original);
                }
            }
        };
        _loading = false;

        ReloadTokens();
    }

    private void Theme_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        var index = Math.Clamp(ThemeCombo.SelectedIndex, 0, ThemeKeys.Length - 1);
        ThemeManager.Apply(ThemeManager.Parse(ThemeKeys[index]));
    }

    private static IApiTokenService? Tokens => (Application.Current as App)?.TokenService;

    private void ReloadTokens()
    {
        TokenList.Items.Clear();
        if (Tokens is null)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var token in Tokens.ListAsync().GetAwaiter().GetResult())
        {
            var status = token.Revoked ? "已撤销" : token.IsExpired(now) ? "已过期" : "已启用";
            var scopes = string.Join(",", token.Scopes);
            TokenList.Items.Add(new TokenListItem(token.Id, $"[{status}] {token.Name}    {scopes}"));
        }
    }

    private sealed record TokenListItem(string Id, string Display)
    {
        public override string ToString() => Display;
    }

    private void CreateToken_Click(object sender, RoutedEventArgs e)
    {
        if (Tokens is null)
        {
            return;
        }

        var dialog = new TokenCreateWindow { Owner = this };
        if (dialog.ShowDialog() != true || dialog.PlainToken is null)
        {
            return;
        }

        ReloadTokens();
        MessageBox.Show(
            this,
            "Token 明文（只显示这一次，请立即复制）：\n\n" + dialog.PlainToken,
            "创建 Token 成功",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private void RevokeToken_Click(object sender, RoutedEventArgs e)
    {
        if (Tokens is null || TokenList.SelectedItem is not TokenListItem item)
        {
            return;
        }

        Tokens.RevokeAsync(item.Id).GetAwaiter().GetResult();
        ReloadTokens();
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(ClipboardSecondsBox.Text.Trim(), out var seconds) || seconds < 0 || seconds > 3600)
        {
            SettingsError.Text = "剪贴板清除秒数必须是 0-3600 的整数";
            return;
        }

        if (!int.TryParse(ApiPortBox.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            SettingsError.Text = "API 端口必须是 1-65535";
            return;
        }

        var options = _vm.Options;
        var presetIndex = Math.Clamp(AutoLockCombo.SelectedIndex, 0, AutoLockPresets.Length - 1);
        options.Vault.AutoLockMinutes = AutoLockPresets[presetIndex].Minutes;
        options.Vault.LockOnSessionLock = LockOnSessionLockCheck.IsChecked == true;
        options.Clipboard.ClearAfterSeconds = seconds;
        options.Startup.Autostart = AutostartCheck.IsChecked == true;
        options.Api.Port = port;
        options.Ui.Theme = ThemeKeys[Math.Clamp(ThemeCombo.SelectedIndex, 0, ThemeKeys.Length - 1)];

        try
        {
            ConfigLoader.Save(PasswordVault.Infrastructure.Storage.AppPaths.CreateDefault().ConfigFile, options);
        }
        catch (Exception ex)
        {
            SettingsError.Text = "保存配置失败: " + ex.Message;
            Log.Warning(ex, "保存配置失败");
            return;
        }

        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath))
            {
                AutostartManager.EnsureRegistered(exePath, options.Startup.Autostart);
            }
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "自启动注册失败");
        }

        _vm.ApplyOptions(options);
        DialogResult = true;
    }
}
