using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Microsoft.Win32;
using PasswordVault.Api;
using PasswordVault.Core.Interfaces;
using PasswordVault.Core.Models;
using PasswordVault.Desktop.ViewModels;
using Serilog;

namespace PasswordVault.Desktop;

/// <summary>
/// 主窗口：三态界面（初始化/解锁/主界面）+ 系统托盘 + 全局快捷键（规格书 7.3）。
/// 关闭按钮 = 隐藏到托盘（后台继续运行），退出只由托盘菜单触发。
/// </summary>
public partial class MainWindow : Window
{
    // 全局快捷键（规格书 7.3）：Ctrl+Shift+P 搜索 / Ctrl+Shift+L 锁定 / Ctrl+Shift+N 新增
    private const int HotkeySearch = 1;
    private const int HotkeyLock = 2;
    private const int HotkeyNew = 3;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;
    private const uint VkP = 0x50;
    private const uint VkL = 0x4C;
    private const uint VkN = 0x4E;
    private const int WmHotkey = 0x0312;

    private readonly MainViewModel _vm;
    private readonly ApiHost _apiHost;
    private bool _isExiting;
    private bool _trayTipShown;
    private bool _hotkeysRegistered;
    private QuickSearchWindow? _quickSearch;

    public MainWindow(MainViewModel vm, ApiHost apiHost)
    {
        _vm = vm;
        _apiHost = apiHost;
        InitializeComponent();
        ThemeManager.StyleWindow(this);
        DataContext = _vm;

        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ViewState))
            {
                UpdateStateUi();
            }
        };
        _vm.OpenUrlHandler = url =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log.Warning(ex, "打开网址失败");
            }
        };

        // 用户活动刷新空闲计时（规格书 12.2）：App 启动时已挂全窗口类处理器，
        // 这里只补窗口内快捷键（全局快捷键关闭时 Ctrl+Shift+P/L/N 在窗口内仍可用）。
        PreviewKeyDown += OnLocalShortcutKey;

        UpdateStateUi();

        // 语言切换后刷新代码侧文案（XAML DynamicResource 自动更新，这里补状态栏/托盘/筛选名）
        LocaleManager.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => LocaleManager.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged()
    {
        UpdateStateUi();
        _ = _vm.RefreshAsync();
    }

    private void UpdateStateUi()
    {
        var badge = _vm.ViewState switch
        {
            AppViewState.Unlocked => LocaleManager.T("Str106"),
            AppViewState.Locked => LocaleManager.T("Str107"),
            _ => LocaleManager.T("Str108"),
        };
        var api = !_vm.Options.Api.Enabled
            ? LocaleManager.T("Str109")
            : _apiHost.IsRunning
                ? _vm.IsUnlocked ? LocaleManager.T("Str110") : LocaleManager.T("Str111")
                : _apiHost.StartError is not null
                    ? LocaleManager.T("Str112")
                    : LocaleManager.T("Str113");
        StateBadge.Text = badge;
        TrayIcon.ToolTipText = "PasswordVault · " + badge;
        TrayApiItem.Header = api;
        TrayApiRetryItem.Visibility =
            _vm.Options.Api.Enabled && !_apiHost.IsRunning ? Visibility.Visible : Visibility.Collapsed;
        TrayLockItem.Visibility = _vm.IsUnlocked ? Visibility.Visible : Visibility.Collapsed;
        TrayUnlockItem.Visibility = _vm.IsUnlocked ? Visibility.Collapsed : Visibility.Visible;
        LockButton.Visibility = _vm.IsUnlocked ? Visibility.Visible : Visibility.Collapsed;

        // 设置只在解锁后可用；锁定态直接隐藏而非置灰——禁用态看不出原因（用户实测）
        var unlocked = _vm.ViewState == AppViewState.Unlocked;
        SettingsButton.Visibility = unlocked ? Visibility.Visible : Visibility.Collapsed;
        TraySettingsItem.Visibility = unlocked ? Visibility.Visible : Visibility.Collapsed;

        switch (_vm.ViewState)
        {
            case AppViewState.NotInitialized:
                SetupPassword.Clear();
                SetupConfirm.Clear();
                SetupPassword.Focus();
                break;
            case AppViewState.Locked:
                UnlockPassword.Clear();
                UnlockPassword.Focus();
                break;
            case AppViewState.Unlocked:
                SetupPassword.Clear();
                SetupConfirm.Clear();
                UnlockPassword.Clear();
                SearchBox.Focus();
                break;
        }
    }

    // ---- 初始化 / 解锁 ----

    private void MasterPassword_Changed(object sender, RoutedEventArgs e)
    {
        if (ReferenceEquals(sender, SetupPassword))
        {
            _vm.MasterPasswordInput = SetupPassword.Password;
        }
        else if (ReferenceEquals(sender, SetupConfirm))
        {
            _vm.ConfirmPasswordInput = SetupConfirm.Password;
        }
        else if (ReferenceEquals(sender, UnlockPassword))
        {
            _vm.MasterPasswordInput = UnlockPassword.Password;
        }
    }

    private async void Initialize_Click(object sender, RoutedEventArgs e) => await RunVaultEntryAsync(() => _vm.InitializeVaultAsync());

    private async void Unlock_Click(object sender, RoutedEventArgs e) => await RunVaultEntryAsync(() => _vm.UnlockAsync());

    private async Task RunVaultEntryAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _vm.ErrorMessage = LocaleManager.T("Str114") + ex.Message;
            Log.Warning(ex, "保险库入口操作失败");
        }
    }

    private void Setup_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _ = RunVaultEntryAsync(() => _vm.InitializeVaultAsync());
        }
    }

    private void Unlock_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _ = RunVaultEntryAsync(() => _vm.UnlockAsync());
        }
    }

    // ---- 列表 / 筛选 / 详情 ----

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        // 程序化刷新（Replace/恢复选中）引发的 SelectionChanged 不再触发刷新，防重入。
        if (_vm.IsUpdatingFilters)
        {
            return;
        }

        _ = _vm.RefreshAsync();
    }

    private void Record_Changed(object sender, RoutedEventArgs e)
    {
        // 多选（Ctrl/Shift）集合同步给 VM，供批量删除使用
        _vm.SelectedRecords = RecordList.SelectedItems.OfType<RecordMetadata>().ToList();
        _ = _vm.ReloadDetailAsync();
    }

    private void RecordList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _ = EditSelectedAsync();
        }
        else if (e.Key == Key.Delete)
        {
            _ = DeleteSelectedAsync();
        }
    }

    private void Record_DoubleClick(object sender, MouseButtonEventArgs e) => _ = EditSelectedAsync();

    private void Reveal_Click(object sender, RoutedEventArgs e)
    {
        _vm.TogglePasswordReveal();
        RevealButton.Content = _vm.IsPasswordRevealed ? LocaleManager.T("Str115") : LocaleManager.T("Str031");
    }

    private async void CopyPassword_Click(object sender, RoutedEventArgs e) => await _vm.CopyPasswordAsync();

    private void CopyUser_Click(object sender, RoutedEventArgs e) => _vm.CopyUserName();

    private void OpenUrl_Click(object sender, RoutedEventArgs e) => _vm.OpenUrl();

    private async void Favorite_Click(object sender, RoutedEventArgs e) => await _vm.ToggleFavoriteAsync();

    private async void Edit_Click(object sender, RoutedEventArgs e) => await EditSelectedAsync();

    private async void Delete_Click(object sender, RoutedEventArgs e) => await DeleteSelectedAsync();

    private async Task EditSelectedAsync()
    {
        if (_vm.Detail is null)
        {
            return;
        }

        var editor = new RecordEditWindow(RecordEditViewModel.FromRecord(_vm.Detail)) { Owner = this };
        if (editor.ShowDialog() == true && editor.Result is not null)
        {
            await RunBusinessAsync(() => _vm.UpdateRecordAsync(editor.Result));
        }
    }

    private async Task DeleteSelectedAsync()
    {
        var selected = RecordList.SelectedItems.OfType<RecordMetadata>().ToList();
        if (selected.Count == 0)
        {
            return;
        }

        // 规格书 7.2：删除操作必须二次确认（多选时明确告知条数）
        var what = selected.Count == 1 ? $"“{selected[0].Title}”" : string.Format(LocaleManager.T("Str116"), selected.Count);
        var confirm = MessageBox.Show(
            this, string.Format(LocaleManager.T("Str117"), what), LocaleManager.T("Str118"),
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm == MessageBoxResult.Yes)
        {
            await RunBusinessAsync(() => _vm.DeleteSelectedAsync());
        }
    }

    private async void New_Click(object sender, RoutedEventArgs e) => await NewRecordAsync();

    private async Task NewRecordAsync()
    {
        var editor = new RecordEditWindow(new RecordEditViewModel()) { Owner = this };
        if (editor.ShowDialog() == true && editor.Result is not null)
        {
            await RunBusinessAsync(() => _vm.CreateRecordAsync(editor.Result));
        }
    }

    private async Task RunBusinessAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _vm.ErrorMessage = LocaleManager.T("Str114") + ex.Message;
            Log.Warning(ex, "业务操作失败");
        }
    }

    private void Lock_Click(object sender, RoutedEventArgs e) => _vm.Lock();

    private void Settings_Click(object sender, RoutedEventArgs e) =>
        new SettingsWindow(_vm) { Owner = this }.ShowDialog();

    // ---- 导入 / 备份 / 恢复 ----

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = LocaleManager.T("Str119"),
            Filter = LocaleManager.T("Str120"),
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        try
        {
            var text = await File.ReadAllTextAsync(dialog.FileName, Encoding.UTF8);
            var preview = Path.GetExtension(dialog.FileName).Equals(".json", StringComparison.OrdinalIgnoreCase)
                ? _vm.PreviewImportJson(text)
                : _vm.PreviewImportCsv(text);

            var window = new ImportPreviewWindow(preview) { Owner = this };
            if (window.ShowDialog() == true)
            {
                await RunBusinessAsync(() => _vm.ConfirmImportAsync(preview));
            }
        }
        catch (Exception ex)
        {
            _vm.ErrorMessage = LocaleManager.T("Str121") + ex.Message;
            Log.Warning(ex, "导入失败");
        }
    }

    private async void Backup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = LocaleManager.T("Str122"),
            Filter = LocaleManager.T("Str123"),
            FileName = $"passwordvault-backup-{DateTime.Now:yyyyMMdd-HHmm}.pvb",
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var prompt = new PasswordPromptWindow(LocaleManager.T("Str124"), requireConfirm: true) { Owner = this };
        if (prompt.ShowDialog() != true || prompt.Result is null)
        {
            return;
        }

        await RunBusinessAsync(() => _vm.BackupAsync(dialog.FileName, prompt.Result));
    }

    private async void Restore_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = LocaleManager.T("Str125"),
            Filter = LocaleManager.T("Str126"),
        };
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var prompt = new PasswordPromptWindow(LocaleManager.T("Str127"), requireConfirm: false, showModeSelector: true) { Owner = this };
        if (prompt.ShowDialog() != true || prompt.Result is null)
        {
            return;
        }

        await RunBusinessAsync(() => _vm.RestoreAsync(dialog.FileName, prompt.Result, prompt.SelectedMode));
    }

    // ---- 托盘（规格书 7.5） ----

    private void TrayIcon_DoubleClick(object sender, RoutedEventArgs e) => ShowMainWindow();

    private void TrayOpen_Click(object sender, RoutedEventArgs e) => ShowMainWindow();

    private void TraySearch_Click(object sender, RoutedEventArgs e) => ShowQuickSearch();

    private void TrayLock_Click(object sender, RoutedEventArgs e) => _vm.Lock();

    private void TrayUnlock_Click(object sender, RoutedEventArgs e)
    {
        ShowMainWindow();
        UnlockPassword.Focus();
    }

    private async void TrayApiRetry_Click(object sender, RoutedEventArgs e)
    {
        await _apiHost.StartAsync();
        if (!_apiHost.IsRunning)
        {
            _vm.StatusText = LocaleManager.T("Str128") + _apiHost.StartError;
            Log.Warning("HTTP API 重试启动失败: {Error}", _apiHost.StartError);
        }

        UpdateStateUi();
    }

    private void TraySettings_Click(object sender, RoutedEventArgs e) =>
        new SettingsWindow(_vm) { Owner = this }.ShowDialog();

    // ---- 修改主密码（规格书 5.5：重封装 DEK，不重加密记录） ----

    private void ChangePassword_Click(object sender, RoutedEventArgs e) => OpenChangePasswordDialog();

    private void TrayChangePassword_Click(object sender, RoutedEventArgs e) => OpenChangePasswordDialog();

    private async void OpenChangePasswordDialog()
    {
        var dialog = new MasterPasswordChangeWindow { Owner = this };
        if (dialog.ShowDialog() != true)
        {
            return;
        }

        var oldPwd = dialog.OldPasswordInput;
        var newPwd = dialog.NewPasswordInput;
        var succeeded = false;
        await RunBusinessAsync(async () =>
        {
            await _vm.ChangeMasterPasswordAsync(oldPwd, newPwd);
            succeeded = true;
        });
        if (succeeded)
        {
            MessageBox.Show(this, LocaleManager.T("Str178"), LocaleManager.T("Str174"),
                MessageBoxButton.OK, MessageBoxImage.Information);
        }

        UpdateStateUi();
    }

    private void TrayExit_Click(object sender, RoutedEventArgs e) => ExitApplication();

    /// <summary>真正的退出路径（托盘菜单、Windows 注销/关机）：绕过“关闭=隐藏到托盘”。</summary>
    public void ExitApplication()
    {
        _isExiting = true;
        Application.Current.Shutdown(0);
    }

    private void ShowMainWindow()
    {
        Show();
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }

        Activate();
    }

    private void ShowQuickSearch()
    {
        if (!_vm.IsUnlocked)
        {
            ShowMainWindow();
            UnlockPassword.Focus();
            return;
        }

        _quickSearch ??= new QuickSearchWindow(_vm, OpenFromSearchAsync);
        _quickSearch.ShowSearch();
    }

    private async Task OpenFromSearchAsync(RecordMetadata metadata)
    {
        ShowMainWindow();
        await _vm.SelectAndLoadDetailAsync(metadata);
    }

    // ---- 关闭 = 隐藏到托盘（验收：关闭窗口后后台继续运行） ----

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_isExiting)
        {
            e.Cancel = true;
            Hide();
            if (!_trayTipShown)
            {
                TrayIcon.ShowBalloonTip(
                    LocaleManager.T("Str129"),
                    LocaleManager.T("Str130"),
                    Hardcodet.Wpf.TaskbarNotification.BalloonIcon.Info);
                _trayTipShown = true;
            }
        }

        base.OnClosing(e);
    }

    protected override void OnClosed(EventArgs e)
    {
        UnregisterHotkeys();
        base.OnClosed(e);
    }

    // ---- 快捷键（规格书 7.3；全局注册可被设置关闭，避免抢占其它软件的按键） ----

    /// <summary>窗口内快捷键：全局快捷键关闭时依然可用；开启时系统层先截获（WM_HOTKEY），不会双触发。</summary>
    private void OnLocalShortcutKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != (ModifierKeys.Control | ModifierKeys.Shift))
        {
            return;
        }

        switch (e.Key)
        {
            case Key.P:
                ShowQuickSearch();
                e.Handled = true;
                break;
            case Key.L:
                _vm.Lock();
                e.Handled = true;
                break;
            case Key.N:
                if (_vm.IsUnlocked)
                {
                    _ = NewRecordAsync();
                }
                else
                {
                    ShowMainWindow();
                }

                e.Handled = true;
                break;
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(HotkeyHook);
        ApplyGlobalHotkeys(_vm.Options.Hotkeys.GlobalEnabled);
    }

    /// <summary>之前被占用的快捷键可能已释放（占用者退出）：窗口重新获得焦点时自动接管。</summary>
    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (_hotkeysRegistered && _hotkeyFailedIds.Count > 0)
        {
            RegisterGlobalHotkeys(new WindowInteropHelper(this).Handle, quiet: true);
        }
    }

    /// <summary>按设置注册/注销系统级全局快捷键（设置页保存后即时生效，无需重启）。
    /// 注册失败=按键已被其它软件占用，不是错误：该键自动退回为仅窗口内可用（OnLocalShortcutKey）。</summary>
    public void ApplyGlobalHotkeys(bool enabled)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || enabled == _hotkeysRegistered)
        {
            return; // 句柄未建：OnSourceInitialized 会按配置补注册
        }

        if (enabled)
        {
            RegisterGlobalHotkeys(hwnd);
        }
        else
        {
            UnregisterHotKey(hwnd, HotkeySearch);
            UnregisterHotKey(hwnd, HotkeyLock);
            UnregisterHotKey(hwnd, HotkeyNew);
            _hotkeyFailedIds.Clear();
        }

        _hotkeysRegistered = enabled;
    }

    /// <summary>注册失败（被占用）的快捷键 Id，窗口激活时静默重试接管。</summary>
    private readonly HashSet<int> _hotkeyFailedIds = [];

    private void RegisterGlobalHotkeys(IntPtr hwnd, bool quiet = false)
    {
        TryRegisterHotkey(hwnd, HotkeySearch, VkP, quiet);
        TryRegisterHotkey(hwnd, HotkeyLock, VkL, quiet);
        TryRegisterHotkey(hwnd, HotkeyNew, VkN, quiet);
    }

    private void TryRegisterHotkey(IntPtr hwnd, int id, uint vk, bool quiet)
    {
        try
        {
            if (RegisterHotKey(hwnd, id, ModControl | ModShift, vk))
            {
                _hotkeyFailedIds.Remove(id);
            }
            else if (!quiet && _hotkeyFailedIds.Add(id))
            {
                Log.Warning("全局快捷键注册失败 #{Id}（按键被其它软件占用，已退回仅窗口内生效）", id);
            }
        }
        catch (Exception ex)
        {
            if (!quiet && _hotkeyFailedIds.Add(id))
            {
                Log.Warning(ex, "全局快捷键注册异常 #{Id}", id);
            }
        }
    }

    private void UnregisterHotkeys()
    {
        if (!_hotkeysRegistered)
        {
            return;
        }

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            UnregisterHotKey(hwnd, HotkeySearch);
            UnregisterHotKey(hwnd, HotkeyLock);
            UnregisterHotKey(hwnd, HotkeyNew);
        }
    }

    private IntPtr HotkeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmHotkey)
        {
            return IntPtr.Zero;
        }

        switch (wParam.ToInt32())
        {
            case HotkeySearch:
                ShowQuickSearch();
                handled = true;
                break;
            case HotkeyLock:
                _vm.Lock();
                handled = true;
                break;
            case HotkeyNew:
                if (_vm.IsUnlocked)
                {
                    _ = NewRecordAsync();
                }
                else
                {
                    ShowMainWindow();
                }

                handled = true;
                break;
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll")]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll")]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
