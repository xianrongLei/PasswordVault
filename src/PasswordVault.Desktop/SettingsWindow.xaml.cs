using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using PasswordVault.Core.Configuration;
using PasswordVault.Core.Interfaces;
using PasswordVault.Desktop.ViewModels;
using PasswordVault.Infrastructure.Configuration;
using PasswordVault.Infrastructure.Startup;
using PasswordVault.Infrastructure.Storage;
using Serilog;

namespace PasswordVault.Desktop;

/// <summary>设置窗口（规格书 7.6 / 12.2）：自动锁定档位、锁屏锁定、剪贴板、自启动、API 端口。</summary>
public partial class SettingsWindow : Window
{
    private static readonly (string Label, int Minutes)[] AutoLockPresets =
    [
        (LocaleManager.T("Str133"), 5), (LocaleManager.T("Str134"), 10), (LocaleManager.T("Str135"), 15),
        (LocaleManager.T("Str136"), 30), (LocaleManager.T("Str137"), 60), (LocaleManager.T("Str138"), 0),
        // 末位=自定义：分钟数从旁边的输入框读取（-1 是哨兵值，不是合法分钟）
        (LocaleManager.T("Str179"), -1),
    ];

    private readonly MainViewModel _vm;
    private bool _loading = true;
    private readonly string _initialTheme;
    private string _initialLanguage = "system";

    private static readonly string[] ThemeKeys = ["system", "light", "dark"];
    private static readonly string[] LanguageKeys = ["system", "zh", "en"];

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
        var presetIndex = Array.FindIndex(AutoLockPresets, p => p.Minutes == options.Vault.AutoLockMinutes);
        AutoLockCombo.SelectedIndex = presetIndex >= 0 ? presetIndex : AutoLockPresets.Length - 1;
        CustomLockMinutesBox.Text = options.Vault.AutoLockMinutes.ToString();
        UpdateCustomLockBoxVisibility();
        LockOnSessionLockCheck.IsChecked = options.Vault.LockOnSessionLock;
        GlobalHotkeyCheck.IsChecked = options.Hotkeys.GlobalEnabled;
        ClipboardSecondsBox.Text = options.Clipboard.ClearAfterSeconds.ToString();
        AutostartCheck.IsChecked = options.Startup.Autostart;
        ApiPortBox.Text = options.Api.Port.ToString();

        // 数据根位置（注册表引导指针；空 = 默认 %LOCALAPPDATA%）
        DataRootBox.Text = DataRootMover.GetConfiguredRoot()?.Trim() ?? string.Empty;

        // 主题选择（即时预览；取消则还原，保存才写入配置）
        _initialTheme = options.Ui.Theme;
        ThemeCombo.Items.Add(LocaleManager.T("Str139"));
        ThemeCombo.Items.Add(LocaleManager.T("Str140"));
        ThemeCombo.Items.Add(LocaleManager.T("Str141"));
        ThemeCombo.SelectedIndex = Math.Max(0, Array.IndexOf(ThemeKeys, _initialTheme));

        // 语言选择（即时生效；取消则还原，保存才写入配置）
        _initialLanguage = _vm.Options.Ui.Language;
        LanguageCombo.Items.Add(LocaleManager.T("Str139"));
        LanguageCombo.Items.Add("中文");
        LanguageCombo.Items.Add("English");
        LanguageCombo.SelectedIndex = Math.Max(0, Array.IndexOf(LanguageKeys, _initialLanguage));
        Closed += (_, _) =>
        {
            if (DialogResult != true)
            {
                var original = ThemeManager.Parse(_initialTheme);
                if (original != ThemeManager.Mode)
                {
                    ThemeManager.Apply(original);
                }

                if (LocaleManager.Parse(_initialLanguage) != LocaleManager.Mode)
                {
                    LocaleManager.Apply(_initialLanguage);
                }
            }
        };
        _loading = false;

        ReloadTokens();
    }

    private void AutoLockCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        UpdateCustomLockBoxVisibility();
    }

    /// <summary>选中「自定义」时显示分钟输入框，其余档位隐藏。</summary>
    private void UpdateCustomLockBoxVisibility()
    {
        var index = Math.Clamp(AutoLockCombo.SelectedIndex, 0, AutoLockPresets.Length - 1);
        CustomLockMinutesBox.Visibility = AutoLockPresets[index].Minutes < 0
            ? Visibility.Visible
            : Visibility.Collapsed;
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

    private void Language_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_loading)
        {
            return;
        }

        var index = Math.Clamp(LanguageCombo.SelectedIndex, 0, LanguageKeys.Length - 1);
        LocaleManager.Apply(LanguageKeys[index]);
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
            var status = token.Revoked ? LocaleManager.T("Str142") : token.IsExpired(now) ? LocaleManager.T("Str143") : LocaleManager.T("Str144");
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

        // 明文展示与复制由 TokenCreateWindow 结果视图负责（可复制的 TextBox）
        ReloadTokens();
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
            SettingsError.Text = LocaleManager.T("Str145");
            return;
        }

        if (!int.TryParse(ApiPortBox.Text.Trim(), out var port) || port is < 1 or > 65535)
        {
            SettingsError.Text = LocaleManager.T("Str146");
            return;
        }

        var options = _vm.Options;
        var presetIndex = Math.Clamp(AutoLockCombo.SelectedIndex, 0, AutoLockPresets.Length - 1);
        var lockMinutes = AutoLockPresets[presetIndex].Minutes;
        if (lockMinutes < 0)
        {
            // 自定义档位：分钟数来自输入框（1-1440）
            if (!int.TryParse(CustomLockMinutesBox.Text.Trim(), out lockMinutes) || lockMinutes is < 1 or > 1440)
            {
                SettingsError.Text = LocaleManager.T("Str180");
                return;
            }
        }

        options.Vault.AutoLockMinutes = lockMinutes;
        options.Vault.LockOnSessionLock = LockOnSessionLockCheck.IsChecked == true;
        options.Hotkeys.GlobalEnabled = GlobalHotkeyCheck.IsChecked == true;
        options.Clipboard.ClearAfterSeconds = seconds;
        options.Startup.Autostart = AutostartCheck.IsChecked == true;
        options.Api.Port = port;
        options.Ui.Theme = ThemeKeys[Math.Clamp(ThemeCombo.SelectedIndex, 0, ThemeKeys.Length - 1)];
        options.Ui.Language = LanguageKeys[Math.Clamp(LanguageCombo.SelectedIndex, 0, LanguageKeys.Length - 1)];

        try
        {
            ConfigLoader.Save(PasswordVault.Infrastructure.Storage.AppPaths.CreateDefault().ConfigFile, options);
        }
        catch (Exception ex)
        {
            SettingsError.Text = LocaleManager.T("Str147") + ex.Message;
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

        // 全局快捷键开关即时生效（不必重启）
        if (Application.Current?.MainWindow is MainWindow mainWindow)
        {
            mainWindow.ApplyGlobalHotkeys(options.Hotkeys.GlobalEnabled);
        }

        DialogResult = true;
    }

    private void BrowseDataRoot_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = LocaleManager.T("Str148"),
        };
        // 默认打开当前数据目录（输入框里的值优先，其次注册表引导的实际根），免去一层层找
        var start = DataRootBox.Text.Trim();
        if (start.Length == 0 || !Directory.Exists(start))
        {
            start = DataRootMover.GetConfiguredRoot() ?? string.Empty;
        }
        if (start.Length > 0 && Directory.Exists(start))
        {
            dialog.InitialDirectory = start;
        }
        if (dialog.ShowDialog(this) == true)
        {
            DataRootBox.Text = dialog.FolderName;
        }
    }

    /// <summary>迁移数据目录：复制整棵数据树 → 写注册表引导 → 提示重启生效。</summary>
    private void ApplyDataRoot_Click(object sender, RoutedEventArgs e)
    {
        var target = DataRootBox.Text.Trim();
        var current = AppPaths.CreateDefault();
        try
        {
            string effectiveRoot;
            if (target.Length == 0)
            {
                effectiveRoot = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    AppPaths.AppFolderName);
            }
            else
            {
                if (!Path.IsPathRooted(target))
                {
                    SettingsError.Text = LocaleManager.T("Str172");
                    return;
                }

                effectiveRoot = Path.Combine(target, AppPaths.AppFolderName);
            }

            var sameRoot = string.Equals(
                Path.GetFullPath(effectiveRoot).TrimEnd('\\'),
                current.Root.TrimEnd('\\'),
                StringComparison.OrdinalIgnoreCase);
            if (sameRoot)
            {
                DataRootMover.SetConfiguredRoot(target.Length == 0 ? null : target);
                MessageBox.Show(this, LocaleManager.T("Str149"),
                    LocaleManager.T("Str150"), MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var (copied, skipped) = DataRootMover.CopyTree(current.Root, effectiveRoot);
            DataRootMover.SetConfiguredRoot(target.Length == 0 ? null : target);
            Log.Information("数据目录迁移：复制 {Copied} 个文件（跳过 {Skipped} 个），重启后生效",
                copied, skipped);
            MessageBox.Show(this,
                string.Format(LocaleManager.T("Str151"), copied, effectiveRoot) +
                (skipped > 0 ? string.Format(LocaleManager.T("Str152"), skipped) : "") +
                LocaleManager.T("Str173"),
                LocaleManager.T("Str153"), MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (Exception ex)
        {
            SettingsError.Text = LocaleManager.T("Str154") + ex.Message;
            Log.Warning(ex, "数据目录迁移失败");
        }
    }
}
