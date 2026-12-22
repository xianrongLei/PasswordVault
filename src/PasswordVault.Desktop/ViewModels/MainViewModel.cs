using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using PasswordVault.Core.Configuration;
using PasswordVault.Core.Exceptions;
using PasswordVault.Core.Interfaces;
using PasswordVault.Core.Models;

namespace PasswordVault.Desktop.ViewModels;

public enum AppViewState
{
    NotInitialized,
    Locked,
    Unlocked,
}

/// <summary>
/// 主窗口视图模型：保险库状态机 + 记录列表/搜索/详情 + 全部业务命令。
/// 只依赖 Core 接口（不触碰 WPF 类型），因此可在测试项目中直接驱动。
/// </summary>
public partial class MainViewModel : ObservableObject
{
    private readonly IVaultManager _vault;
    private readonly IPasswordService _passwords;
    private readonly IImportService _import;
    private readonly IBackupService _backup;
    private readonly IClipboardService _clipboard;
    private AppOptions _options;

    public MainViewModel(
        IVaultManager vault,
        IPasswordService passwords,
        IImportService import,
        IBackupService backup,
        IClipboardService clipboard,
        AppOptions options)
    {
        _vault = vault;
        _passwords = passwords;
        _import = import;
        _backup = backup;
        _clipboard = clipboard;
        _options = options;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUnlocked))]
    [NotifyPropertyChangedFor(nameof(IsLocked))]
    private AppViewState _viewState = AppViewState.NotInitialized;

    [ObservableProperty]
    private string? _errorMessage;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private string _searchText = string.Empty;

    // 搜索词变化必须主动触发过滤：此前只有 ActiveFilter 变化才刷新，导致输入后无反应、
    // 切换分类才显示结果。XAML 绑定已带 Delay=150 防抖，RefreshAsync 自带重入保护。
    partial void OnSearchTextChanged(string value)
    {
        if (IsUnlocked)
        {
            _ = RefreshAsync();
        }
    }

    /// <summary>null = 全部；"__fav__" = 收藏；其余 = 分类名。</summary>
    [ObservableProperty]
    private string? _activeFilter;

    [ObservableProperty]
    private RecordMetadata? _selectedRecord;

    /// <summary>多选集合（由视图从 SelectedItems 同步；Ctrl/Shift 多选时大于 1 项）。</summary>
    public IReadOnlyList<RecordMetadata> SelectedRecords { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RevealedPassword))]
    private bool _isPasswordRevealed;

    [ObservableProperty]
    private PasswordRecord? _detail;

    /// <summary>初始化/解锁输入（视图用 PasswordBox，代码后置同步到这里，避免明文常驻绑定）。</summary>
    public string MasterPasswordInput { get; set; } = string.Empty;

    public string ConfirmPasswordInput { get; set; } = string.Empty;

    public ObservableCollection<RecordMetadata> Records { get; } = [];

    public ObservableCollection<string> FilterItems { get; } = [];

    public PasswordRecord? DetailCopyTarget => Detail;

    public bool IsUnlocked => ViewState == AppViewState.Unlocked;

    public bool IsLocked => ViewState != AppViewState.Unlocked;

    public string? RevealedPassword => IsPasswordRevealed ? Detail?.Password : null;

    /// <summary>由视图注入：打开网址（Process.Start 属于 UI 侧行为）。</summary>
    public Action<string>? OpenUrlHandler { get; set; }

    public AppOptions Options => _options;

    public void ApplyOptions(AppOptions options) => _options = options;

    public async Task InitializeFromVaultAsync()
    {
        await _vault.RefreshStateAsync();
        ViewState = MapState(_vault.State);
        if (IsUnlocked)
        {
            await RefreshAsync();
        }
    }

    public async Task InitializeVaultAsync()
    {
        ErrorMessage = null;
        if (MasterPasswordInput != ConfirmPasswordInput)
        {
            ErrorMessage = LocaleManager.T("Str159");
            return;
        }

        try
        {
            await _vault.InitializeAsync(MasterPasswordInput);
            OnUnlocked();
            await RefreshAsync();
        }
        catch (VaultException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    public async Task UnlockAsync()
    {
        ErrorMessage = null;
        try
        {
            await _vault.UnlockAsync(MasterPasswordInput);
            MasterPasswordInput = string.Empty;
            OnUnlocked();
            await RefreshAsync();
        }
        catch (IncorrectMasterPasswordException)
        {
            ErrorMessage = LocaleManager.T("Str160");
        }
        catch (VaultException ex)
        {
            ErrorMessage = ex.Message;
        }
    }

    /// <summary>修改主密码（规格书 5.5）：Core 重封装 DEK 后保险库处于解锁态，同步刷新界面。</summary>
    public async Task ChangeMasterPasswordAsync(string oldPassword, string newPassword)
    {
        ErrorMessage = null;
        try
        {
            await _vault.ChangeMasterPasswordAsync(oldPassword, newPassword);
            MasterPasswordInput = string.Empty;
            ConfirmPasswordInput = string.Empty;
            OnUnlocked();
            await RefreshAsync();
        }
        catch (IncorrectMasterPasswordException)
        {
            ErrorMessage = LocaleManager.T("Str160");
        }
    }

    public void Lock()
    {
        _vault.Lock();
        MasterPasswordInput = string.Empty;
        ConfirmPasswordInput = string.Empty;
        Detail = null;
        SelectedRecord = null;
        Records.Clear();
        FilterItems.Clear();
        IsPasswordRevealed = false;
        ViewState = AppViewState.Locked;
        StatusText = LocaleManager.T("Str019");
    }

    private void OnUnlocked()
    {
        ViewState = AppViewState.Unlocked;
        ErrorMessage = null;
        NotifyActivity();
    }

    public async Task RefreshAsync()
    {
        // 重入保护：FilterItems/Records 的 Clear 会同步触发 SelectionChanged，
        // 其处理器可能再次调用本方法（SQLite 快路径同步完成时嵌套执行），
        // 导致 Clear 与 Add 之间被插入另一轮 Clear+Add，筛选条目翻倍。
        if (_isRefreshing)
        {
            _refreshPending = true;
            return;
        }

        _isRefreshing = true;
        try
        {
            do
            {
                _refreshPending = false;
                await RefreshCoreAsync();
            }
            while (_refreshPending);
        }
        finally
        {
            _isRefreshing = false;
        }
    }

    /// <summary>视图筛选列表事件处理器据此忽略程序化刷新引发的 SelectionChanged。</summary>
    public bool IsUpdatingFilters => _suppressFilterEvent;

    private bool _isRefreshing;
    private bool _refreshPending;
    private bool _suppressFilterEvent;
    private string? _appliedFilter;

    private async Task RefreshCoreAsync()
    {
        ErrorMessage = null;
        try
        {
            var category = ActiveFilter is null or FilterAll or FilterFavorites ? null : ActiveFilter;
            var favoritesOnly = ActiveFilter == FilterFavorites;

            // 必须在 Replace 之前捕获：Replace 引发的容器重建会把绑定值同步写空。
            var previousFilter = ActiveFilter;
            var previousId = SelectedRecord?.Id;

            var list = await _passwords.ListAsync(
                SearchText, category, tag: null, favoritesOnly);

            Replace(Records, list);

            var allCategories = await _passwords.ListCategoriesAsync();
            var filters = new List<string> { FilterAll, FilterFavorites };
            filters.AddRange(allCategories);

            // 抑制 Replace 引发的 SelectionChanged 回流；替换后恢复原选中项。
            _suppressFilterEvent = true;
            try
            {
                Replace(FilterItems, filters);
                ActiveFilter = previousFilter is not null && filters.Contains(previousFilter)
                    ? previousFilter
                    : FilterAll;
            }
            finally
            {
                _suppressFilterEvent = false;
            }

            // 选中策略：切换筛选后默认选中第一条（没有则清空）；
            // 其他刷新（收藏/编辑/删除后）保持原选中，记录不在列表里才回退第一条。
            var filterChanged = _appliedFilter != ActiveFilter;
            _appliedFilter = ActiveFilter;
            var target = filterChanged
                ? Records.FirstOrDefault()
                : Records.FirstOrDefault(r => r.Id == previousId) ?? Records.FirstOrDefault();
            SelectedRecord = target;

            StatusText = string.Format(LocaleManager.T("Str161"), Records.Count);
            await ReloadDetailAsync();
        }
        catch (VaultLockedException)
        {
            Lock();
        }
    }

    public const string FilterAll = "__all__";
    public const string FilterFavorites = "__favorites__";

    public async Task SelectAndLoadDetailAsync(RecordMetadata metadata)
    {
        SelectedRecord = metadata;
        await ReloadDetailAsync();
    }

    public async Task ReloadDetailAsync()
    {
        if (SelectedRecord is null)
        {
            Detail = null;
            IsPasswordRevealed = false;
            return;
        }

        try
        {
            Detail = await _passwords.GetAsync(SelectedRecord.Id);
            NotifyActivity();
        }
        catch (VaultLockedException)
        {
            Lock();
        }
        catch (KeyNotFoundException)
        {
            Detail = null;
        }
    }

    public async Task<PasswordRecord> CreateRecordAsync(PasswordRecord record)
    {
        var created = await _passwords.CreateAsync(record);
        await RefreshAsync();
        await SelectAndLoadDetailAsync(RecordMetadata.From(created));
        return created;
    }

    public async Task UpdateRecordAsync(PasswordRecord record)
    {
        await _passwords.UpdateAsync(record);
        await RefreshAsync();
    }

    /// <summary>删除选中项（支持多选批量，单事务）；返回实际删除条数。</summary>
    public async Task<int> DeleteSelectedAsync()
    {
        var ids = SelectedRecords.Count > 0
            ? SelectedRecords.Select(r => r.Id).Distinct().ToList()
            : SelectedRecord is null ? [] : [SelectedRecord.Id];
        if (ids.Count == 0)
        {
            return 0;
        }

        var deleted = ids.Count == 1
            ? await _passwords.DeleteAsync(ids[0]) ? 1 : 0
            : await _passwords.DeleteManyAsync(ids);

        SelectedRecords = [];
        SelectedRecord = null;
        Detail = null;
        await RefreshAsync();
        return deleted;
    }

    public async Task ToggleFavoriteAsync()
    {
        if (SelectedRecord is null)
        {
            return;
        }

        await _passwords.ToggleFavoriteAsync(SelectedRecord.Id);
        await RefreshAsync();
    }

    public async Task CopyPasswordAsync()
    {
        if (SelectedRecord is null)
        {
            return;
        }

        try
        {
            var record = await _passwords.GetAsync(SelectedRecord.Id);
            _clipboard.CopySecret(record.Password, _options.Clipboard.ClearAfterSeconds);
            StatusText = string.Format(LocaleManager.T("Str162"), _options.Clipboard.ClearAfterSeconds);
            NotifyActivity();
        }
        catch (VaultLockedException)
        {
            Lock();
        }
    }

    public void CopyUserName()
    {
        if (Detail is { UserName.Length: > 0 })
        {
            _clipboard.CopyText(Detail.UserName);
            StatusText = LocaleManager.T("Str163");
        }
    }

    public void OpenUrl()
    {
        if (Detail is { Url.Length: > 0 })
        {
            OpenUrlHandler?.Invoke(Detail.Url);
        }
    }

    public void TogglePasswordReveal()
    {
        IsPasswordRevealed = !IsPasswordRevealed;
        if (IsPasswordRevealed)
        {
            NotifyActivity();
        }
    }

    public ImportPreview PreviewImportCsv(string csvText) => _import.PreviewCsv(csvText);

    public ImportPreview PreviewImportJson(string jsonText) => _import.PreviewJson(jsonText);

    public async Task<ImportResult> ConfirmImportAsync(ImportPreview preview)
    {
        var result = await _import.ImportAsync(preview);
        StatusText = string.Format(LocaleManager.T("Str164"), result.Imported, result.Skipped);
        await RefreshAsync();
        return result;
    }

    public async Task<BackupResult> BackupAsync(string filePath, string backupPassword)
    {
        var result = await _backup.CreateBackupAsync(filePath, backupPassword);
        StatusText = string.Format(LocaleManager.T("Str165"), result.RecordCount);
        return result;
    }

    public async Task<RestoreResult> RestoreAsync(string filePath, string backupPassword, RestoreMode mode)
    {
        var result = await _backup.RestoreBackupAsync(filePath, backupPassword, mode);
        StatusText = string.Format(LocaleManager.T("Str166"), result.Imported, result.Skipped);
        await RefreshAsync();
        return result;
    }

    // ---- 自动锁定（规格书 12.2：空闲判断含用户操作与敏感读取） ----

    public DateTime LastActivityUtc { get; private set; } = DateTime.UtcNow;

    public void NotifyActivity() => LastActivityUtc = DateTime.UtcNow;

    /// <summary>空闲是否超时（AutoLockMinutes=0 表示永不）。由宿主计时器周期调用。</summary>
    public bool IsIdleTimeoutElapsed(Func<DateTime> utcNow)
    {
        var minutes = _options.Vault.AutoLockMinutes;
        return minutes > 0 && (utcNow() - LastActivityUtc).TotalMinutes >= minutes;
    }

    /// <summary>计时器回调：超时则锁定。返回是否触发了锁定。
    /// inForeground=true 表示任一 PasswordVault 窗口正在前台（用户正在使用）：
    /// 刷新活动时间并暂停倒计时——锁定倒计时从「离开软件」那一刻重新开始。</summary>
    public bool CheckIdleLock(Func<DateTime>? utcNow = null, bool inForeground = false)
    {
        utcNow ??= () => DateTime.UtcNow;
        if (inForeground)
        {
            LastActivityUtc = utcNow();
            return false;
        }

        if (IsUnlocked && IsIdleTimeoutElapsed(utcNow))
        {
            Lock();
            return true;
        }

        return false;
    }

    private static AppViewState MapState(VaultState state) => state switch
    {
        VaultState.NotInitialized => AppViewState.NotInitialized,
        VaultState.Locked => AppViewState.Locked,
        VaultState.Unlocked => AppViewState.Unlocked,
        _ => AppViewState.Locked,
    };

    private static void Replace<T>(ObservableCollection<T> target, IReadOnlyList<T> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }
}
