using PasswordVault.Core.Configuration;
using PasswordVault.Core.Interfaces;
using PasswordVault.Desktop.ViewModels;
using Xunit;

namespace PasswordVault.Desktop.Tests;

/// <summary>主视图模型：三态流转、搜索筛选、锁定、剪贴板参数、空闲自动锁定（规格书 7/12.2）。</summary>
public class MainViewModelTests
{
    private static (MainViewModel Vm, FakeVault Vault, FakePasswords Passwords, FakeClipboard Clipboard) Create(
        int autoLockMinutes = 15)
    {
        var vault = new FakeVault();
        var passwords = new FakePasswords();
        var clipboard = new FakeClipboard();
        var options = new AppOptions();
        options.Vault.AutoLockMinutes = autoLockMinutes;
        options.Clipboard.ClearAfterSeconds = 30;
        var vm = new MainViewModel(vault, passwords, new FakeImport(), new FakeBackup(), clipboard, options);
        return (vm, vault, passwords, clipboard);
    }

    [Fact]
    public async Task 修改主密码成功后保持解锁态并轮换口令()
    {
        var (vm, vault, _, _) = Create();
        vault.CorrectMasterPassword = "Pv@Old-Password-1";

        await vm.ChangeMasterPasswordAsync("Pv@Old-Password-1", "Pv@New-Password-1");

        Assert.Single(vault.PasswordChanges);
        Assert.Equal(("Pv@Old-Password-1", "Pv@New-Password-1"), vault.PasswordChanges[0]);
        Assert.Equal("Pv@New-Password-1", vault.CorrectMasterPassword);
        Assert.Equal(AppViewState.Unlocked, vm.ViewState);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task 修改主密码旧密码错误时报错且不轮换()
    {
        var (vm, vault, _, _) = Create();
        vault.CorrectMasterPassword = "Pv@Old-Password-1";

        await vm.ChangeMasterPasswordAsync("wrong", "Pv@New-Password-1");

        Assert.Empty(vault.PasswordChanges);
        Assert.Equal("Pv@Old-Password-1", vault.CorrectMasterPassword);
        Assert.False(string.IsNullOrEmpty(vm.ErrorMessage));
    }

    [Fact]
    public async Task 筛选列表事件重入刷新不会重复条目()
    {
        // 回归：FilterItems.Clear 同步触发 SelectionChanged，处理器再调 RefreshAsync；
        // 假服务同步完成 → 嵌套的 Clear+Add 插进外层的 Clear 与 Add 之间，
        // 「全部密码/收藏」各出现两遍（用户实测 4 行）。
        var (vm, _, _, _) = Create();
        // 复刻真实 Filter_Changed：程序化刷新期间(IsUpdatingFilters)不重入。
        // 旧版没有该防护 → Clear 与 Add 之间嵌套一轮 Clear+Add → 条目翻倍。
        vm.FilterItems.CollectionChanged += (_, _) =>
        {
            if (!vm.IsUpdatingFilters)
            {
                _ = vm.RefreshAsync();
            }
        };

        await vm.RefreshAsync();

        Assert.Equal(2, vm.FilterItems.Count);
        Assert.Equal(2, vm.FilterItems.Distinct().Count());
    }

    private static async Task<(MainViewModel Vm, FakeClipboard Clipboard)> UnlockedVmAsync(
        params Core.Models.PasswordRecord[] records)
    {
        var (vm, vault, passwords, clipboard) = Create();
        passwords.Store.AddRange(records);
        await vault.InitializeAsync("mmpwd");
        vm.MasterPasswordInput = "mmpwd";
        await vm.UnlockAsync();
        return (vm, clipboard);
    }

    [Fact]
    public async Task 初始化_两次输入不一致_报错且不初始化()
    {
        var (vm, vault, _, _) = Create();
        vm.MasterPasswordInput = "abcdef12";
        vm.ConfirmPasswordInput = "abcdef13";
        await vm.InitializeVaultAsync();
        Assert.False(vault.Initialized);
        Assert.Equal("两次输入的主密码不一致", vm.ErrorMessage);
    }

    [Fact]
    public async Task 初始化_两次一致_进入已解锁()
    {
        var (vm, vault, _, _) = Create();
        vm.MasterPasswordInput = "abcdef12";
        vm.ConfirmPasswordInput = "abcdef12";
        await vm.InitializeVaultAsync();
        Assert.True(vault.Initialized);
        Assert.True(vm.IsUnlocked);
        Assert.Equal(AppViewState.Unlocked, vm.ViewState);
    }

    [Fact]
    public async Task 解锁_主密码错误_显示错误并保持锁定()
    {
        var (vm, vault, _, _) = Create();
        await vault.InitializeAsync("mmpwd");
        vault.Lock();
        vm.MasterPasswordInput = "wrong";
        await vm.UnlockAsync();
        Assert.False(vm.IsUnlocked);
        Assert.Equal("主密码不正确", vm.ErrorMessage);
    }

    [Fact]
    public async Task 解锁成功_加载记录与筛选列表()
    {
        var (vm, _) = await UnlockedVmAsync(
            TestRecords.Make("a", "GitHub", "工作"),
            TestRecords.Make("b", "Google", "个人"));
        Assert.Equal(2, vm.Records.Count);
        Assert.Contains(MainViewModel.FilterAll, vm.FilterItems);
        Assert.Contains(MainViewModel.FilterFavorites, vm.FilterItems);
        Assert.Contains("工作", vm.FilterItems);
        Assert.Contains("个人", vm.FilterItems);
    }

    [Fact]
    public async Task 锁定_清空记录列表并回到锁定态()
    {
        var (vm, _) = await UnlockedVmAsync(TestRecords.Make("a", "GitHub", "工作"));
        vm.Lock();
        Assert.Empty(vm.Records);
        Assert.Equal(AppViewState.Locked, vm.ViewState);
        Assert.Null(vm.Detail);
    }

    [Fact]
    public async Task 搜索_按关键词过滤列表()
    {
        var (vm, _) = await UnlockedVmAsync(
            TestRecords.Make("a", "GitHub", "工作"),
            TestRecords.Make("b", "Google", "个人"));
        vm.SearchText = "hub";
        await vm.RefreshAsync();
        Assert.Single(vm.Records);
        Assert.Equal("GitHub", vm.Records[0].Title);
    }

    [Fact]
    public async Task 搜索_仅改搜索词即自动过滤_无需手动刷新()
    {
        // 回归：曾漏挂 OnSearchTextChanged，输入后列表不动、切分类才出结果。
        var (vm, _) = await UnlockedVmAsync(
            TestRecords.Make("a", "GitHub", "工作"),
            TestRecords.Make("b", "Google", "个人"));
        vm.SearchText = "hub";
        await Task.Yield();
        Assert.Single(vm.Records);
        Assert.Equal("GitHub", vm.Records[0].Title);

        vm.SearchText = string.Empty;
        await Task.Yield();
        Assert.Equal(2, vm.Records.Count);
    }

    [Fact]
    public async Task 筛选_只看收藏()
    {
        var (vm, _) = await UnlockedVmAsync(
            TestRecords.Make("a", "GitHub", "工作", favorite: true),
            TestRecords.Make("b", "Google", "个人"));
        vm.ActiveFilter = MainViewModel.FilterFavorites;
        await vm.RefreshAsync();
        Assert.Single(vm.Records);
        Assert.Equal("GitHub", vm.Records[0].Title);
    }

    [Fact]
    public async Task 复制密码_按配置秒数安排清除()
    {
        var (vm, clipboard) = await UnlockedVmAsync(TestRecords.Make("a", "GitHub", "工作", pwd: "topsecret"));
        await vm.SelectAndLoadDetailAsync(vm.Records[0]);
        await vm.CopyPasswordAsync();
        Assert.Equal(("topsecret", 30), clipboard.SecretCopies.Single());
    }

    [Fact]
    public async Task 空闲超时_自动锁定并返回true()
    {
        var (vm, vault, passwords, _) = Create(autoLockMinutes: 1);
        passwords.Store.Add(TestRecords.Make("a", "GitHub", "工作"));
        await vault.InitializeAsync("mmpwd");
        vm.MasterPasswordInput = "mmpwd";
        await vm.UnlockAsync();
        Assert.True(vm.CheckIdleLock(() => DateTime.UtcNow.AddMinutes(2)));
        Assert.False(vm.IsUnlocked);
    }

    [Fact]
    public async Task 永不锁定档位_空闲检查始终false()
    {
        var (vm, vault, passwords, _) = Create(autoLockMinutes: 0);
        passwords.Store.Add(TestRecords.Make("a", "GitHub", "工作"));
        await vault.InitializeAsync("mmpwd");
        vm.MasterPasswordInput = "mmpwd";
        await vm.UnlockAsync();
        Assert.False(vm.CheckIdleLock(() => DateTime.UtcNow.AddHours(5)));
        Assert.True(vm.IsUnlocked);
    }

    [Fact]
    public async Task 前台使用中暂停倒计时_离开软件后从离开时刻重新计时()
    {
        var (vm, vault, passwords, _) = Create(autoLockMinutes: 1);
        passwords.Store.Add(TestRecords.Make("a", "GitHub", "工作"));
        await vault.InitializeAsync("mmpwd");
        vm.MasterPasswordInput = "mmpwd";
        await vm.UnlockAsync();

        // 前台=正在使用：无论距上次操作多久都不锁，且持续刷新活动时间
        for (var i = 0; i < 3; i++)
        {
            Assert.False(vm.CheckIdleLock(inForeground: true));
        }

        Assert.True(vm.IsUnlocked);

        // 离开软件后：倒计时从最后一次前台时刻重新开始
        Assert.False(vm.CheckIdleLock(() => DateTime.UtcNow.AddSeconds(30), inForeground: false));
        Assert.True(vm.CheckIdleLock(() => DateTime.UtcNow.AddMinutes(2), inForeground: false));
        Assert.False(vm.IsUnlocked);
    }

    [Fact]
    public async Task 新增记录_写入后选中并加载详情()
    {
        var (vm, _) = await UnlockedVmAsync();
        await vm.CreateRecordAsync(TestRecords.Make("new1", "NewSite", "个人"));
        Assert.Single(vm.Records);
        Assert.NotNull(vm.SelectedRecord);
        Assert.NotNull(vm.Detail);
        Assert.Equal("NewSite", vm.Detail!.Title);
    }

    [Fact]
    public async Task 删除记录_从列表移除并清空详情()
    {
        var (vm, _) = await UnlockedVmAsync(TestRecords.Make("a", "GitHub", "工作"));
        await vm.SelectAndLoadDetailAsync(vm.Records[0]);
        await vm.DeleteSelectedAsync();
        Assert.Empty(vm.Records);
        Assert.Null(vm.Detail);
    }

    [Fact]
    public async Task 切换收藏_写回存储()
    {
        var (vm, _) = await UnlockedVmAsync(TestRecords.Make("a", "GitHub", "工作"));
        await vm.SelectAndLoadDetailAsync(vm.Records[0]);
        await vm.ToggleFavoriteAsync();
        Assert.True(vm.Detail!.Favorite);
    }
}
