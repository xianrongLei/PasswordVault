using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using PasswordVault.Api;
using PasswordVault.Core.Configuration;
using PasswordVault.Core.Exceptions;
using PasswordVault.Core.Interfaces;
using PasswordVault.Core.Models;
using PasswordVault.Desktop.Services;
using PasswordVault.Desktop.ViewModels;
using PasswordVault.Infrastructure.Configuration;
using PasswordVault.Infrastructure.Database;
using PasswordVault.Infrastructure.KeyManagement;
using PasswordVault.Infrastructure.Logging;
using PasswordVault.Infrastructure.Repositories;
using PasswordVault.Infrastructure.Services;
using PasswordVault.Infrastructure.Startup;
using PasswordVault.Infrastructure.Storage;
using Serilog;

namespace PasswordVault.Desktop;

/// <summary>
/// 单进程宿主。启动顺序：单实例检测 → 数据目录 → 日志 → 配置 → 数据库/保险库/服务
/// → 自启动 → API 宿主 → 主窗口 → 自动锁定计时器与锁屏监听。
/// GUI 与 HTTP API 共享同一套 Core 业务逻辑。
/// </summary>
public partial class App : Application
{
    private SingleInstance? _instance;
    private AppPaths? _paths;
    private AppOptions? _options;
    private SqliteConnectionFactory? _dbFactory;
    private IVaultManager? _vault;
    private ApiHost? _apiHost;
    private ClipboardService? _clipboard;
    private MainViewModel? _mainViewModel;
    private DispatcherTimer? _idleTimer;

    /// <summary>业务服务（GUI 与阶段 5 的 HTTP API 共用同一实例）。</summary>
    public IPasswordService? PasswordService { get; private set; }

    public IImportService? ImportService { get; private set; }

    public IBackupService? BackupService { get; private set; }

    /// <summary>Agent Token 管理（设置页与 HTTP API 共用）。</summary>
    public IApiTokenService? TokenService { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 0. CLI 模式：--create-token <名称> [--scopes a,b,c] 创建 Agent Token 并向控制台打印明文后退出
        //    （规格书 8.7：Token 明文仅创建时展示一次；供无法操作 GUI 的场景/Agent 使用。
        //     不带 --scopes 时为 Agent 默认只读权限，不会意外授予写权限）
        if (e.Args.Length >= 2 &&
            string.Equals(e.Args[0], "--create-token", StringComparison.OrdinalIgnoreCase))
        {
            string? scopesArg = null;
            for (int i = 2; i < e.Args.Length - 1; i++)
            {
                if (string.Equals(e.Args[i], "--scopes", StringComparison.OrdinalIgnoreCase))
                {
                    scopesArg = e.Args[i + 1];
                }
            }

            CreateTokenCliAndExit(e.Args[1].Trim(), scopesArg);
            return;
        }

        // 0.1 CLI 模式：--init <主密码> 初始化保险库（无人值守/验收用；密码不落日志）
        if (e.Args.Length >= 2 && string.Equals(e.Args[0], "--init", StringComparison.OrdinalIgnoreCase))
        {
            InitCliAndExit(e.Args[1]);
            return;
        }

        // 0.2 静默启动（开机自启 Run 键附带 --silent）：只挂托盘图标不弹主窗口；
        //     首次运行（保险库未初始化）例外，仍开窗完成初始化向导。
        bool silent = e.Args.Any(a => string.Equals(a, "--silent", StringComparison.OrdinalIgnoreCase));

        // 1. 单实例：第二个实例负责通知已运行实例显示窗口，然后自行退出
        _instance = SingleInstance.TryAcquire();
        if (_instance is null)
        {
            SingleInstance.NotifyRunningInstance();
            Shutdown(0);
            return;
        }

        // 2. 用户数据目录（%LOCALAPPDATA%\PasswordVault）
        _paths = AppPaths.CreateDefault();
        _paths.EnsureDirectories();

        // 3. 日志（禁止写入密码、主密码、Token、密钥）
        LogSetup.Configure(_paths);
        Log.Information("PasswordVault 正在启动，数据目录: {Root}", _paths.Root);

        // 4. 配置（首次运行生成默认 appsettings.json）
        try
        {
            _options = ConfigLoader.Load(_paths);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "配置加载失败，使用默认配置");
            _options = new AppOptions();
        }

        // 4.1 主题：应用调色板；各窗口构造函数调用 ThemeManager.StyleWindow（渲染前配色），
        // Loaded 类处理器兜底深色标题栏（DWM，此时句柄已建）。
        ThemeManager.Apply(ThemeManager.Parse(_options.Ui.Theme));
        LocaleManager.Apply(LocaleManager.Parse(_options.Ui.Language));
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is Window w)
                {
                    ThemeManager.ApplyWindowChrome(w);
                }
            }));

        // 5. 数据库：建库 + 版本化迁移 + 保险库状态管理器（GUI 与 API 共享同一实例）
        _dbFactory = new SqliteConnectionFactory(_paths.DbFile);
        var appliedVersions = new DatabaseMigrator(_dbFactory).MigrateAsync().GetAwaiter().GetResult();
        _vault = new VaultManager(new VaultConfigRepository(_dbFactory));
        _vault.RefreshStateAsync().GetAwaiter().GetResult();

        // 5.1 业务服务：GUI 与 HTTP API 之后都只调用这一套（禁止各实现一份）
        var passwordRepository = new PasswordRepository(_dbFactory);
        var auditRepository = new AuditLogRepository(_dbFactory);
        var passwordService = new PasswordService(_vault, passwordRepository, auditRepository);
        PasswordService = passwordService;
        ImportService = new ImportService(_vault, passwordRepository, passwordService, auditRepository);
        BackupService = new BackupService(_vault, passwordRepository, passwordService, auditRepository);

        // 5.2 视图模型：剪贴板清理结果通过状态栏告知用户（规格书 7.4）
        _clipboard = new ClipboardService(message =>
        {
            if (_mainViewModel is not null)
            {
                _mainViewModel.StatusText = message;
            }
        });
        _mainViewModel = new MainViewModel(
            _vault, passwordService, ImportService, BackupService, _clipboard, _options);
        _mainViewModel.InitializeFromVaultAsync().GetAwaiter().GetResult();

        // 5.3 活动侦测（规格书 12.2）：任一窗口的按键/鼠标操作都算活动。
        // 类处理器挂在 Window 类上，事件沿隧道路由经过窗口即触发——弹窗
        // （记录编辑/设置/快速搜索）里的操作同样重置空闲计时，修复“只有主窗口算活动”的盲区。
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewKeyDownEvent,
            new KeyEventHandler((_, _) => _mainViewModel.NotifyActivity()));
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseDownEvent,
            new MouseButtonEventHandler((_, _) => _mainViewModel.NotifyActivity()));

        Log.Information("数据库迁移完成（本次应用版本: {Versions}），保险库状态: {State}",
            appliedVersions.Count == 0 ? "无" : string.Join(",", appliedVersions), _vault.State);

        // 6. Windows 自启动（当前用户登录）；失败不影响本次运行
        try
        {
            // 单文件发布下 Assembly.Location 为空，统一使用 Environment.ProcessPath
            var exePath = Environment.ProcessPath
                ?? Path.Combine(AppContext.BaseDirectory, "PasswordVault.exe");
            var ok = AutostartManager.EnsureRegistered(exePath, _options.Startup.Autostart);
            Log.Information("自启动注册: 期望={Enabled}, 结果={Result}",
                _options.Startup.Autostart, ok ? "成功" : "失败");
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "自启动注册异常");
        }

        // 7. HTTP API 宿主（阶段 5）：与 GUI 共享同一套业务服务；启动失败不影响 GUI
        TokenService = new ApiTokenService(_dbFactory);
        _apiHost = new ApiHost(
            _options.Api,
            _vault,
            passwordService,
            TokenService,
            lockVault: () => Dispatcher.Invoke(_mainViewModel.Lock),
            audit: (actor, action, recordId, result) =>
                _ = SafeAuditAsync(auditRepository, actor, action, recordId, result),
            onError: (ex, message) => Log.Warning(ex, "{Message}", message));
        _apiHost.StartAsync().GetAwaiter().GetResult();
        if (_apiHost.IsRunning)
        {
            Log.Information("HTTP API 监听于 {Address}", _apiHost.BoundAddress);
        }
        else if (_options.Api.Enabled)
        {
            Log.Warning("HTTP API 启动失败: {Error}", _apiHost.StartError);
        }

        // 8. 主窗口 + 监听第二实例发来的“显示窗口”信号
        var window = new MainWindow(_mainViewModel, _apiHost);
        _instance.StartShowListener(() => Dispatcher.Invoke(() =>
        {
            if (!window.IsVisible)
            {
                window.Show();
            }
            if (window.WindowState == WindowState.Minimized)
            {
                window.WindowState = WindowState.Normal;
            }
            window.Activate();
            window.Topmost = true;
            window.Topmost = false;
        }));
        MainWindow = window;
        if (!silent || _mainViewModel.ViewState == AppViewState.NotInitialized)
        {
            window.Show();
        }
        else
        {
            Log.Information("静默启动：仅托盘图标常驻（双击图标可打开界面）");
        }

        // 9. 空闲自动锁定（规格书 12.2）：每 30 秒检查一次。
        //    任一 PasswordVault 窗口在前台 = 正在使用 → 暂停倒计时；
        //    倒计时从「离开软件」（切到别的程序/最小化）那一刻重新开始。
        _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _idleTimer.Tick += (_, _) =>
        {
            var inForeground = Windows.OfType<Window>().Any(w => w.IsVisible && w.IsActive);
            if (_mainViewModel.CheckIdleLock(inForeground: inForeground))
            {
                Log.Information("空闲超时，保险库已自动锁定");
            }
        };
        _idleTimer.Start();

        // 10. Windows 锁屏自动锁定（可设置开关）
        SystemEvents.SessionSwitch += OnSessionSwitch;

        // 10.1 系统主题切换：跟随模式下即时换肤
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        // 11. 注销/关机：先锁定保险库再优雅退出（主窗口关闭按钮只隐藏到托盘）
        SessionEnding += (_, _) =>
        {
            _mainViewModel?.Lock();
            window.ExitApplication();
        };

        Log.Information("启动完成");
    }

    /// <summary>CLI：初始化保险库（等价 GUI 首次向导；密码不出现在任何日志行）。</summary>
    private void InitCliAndExit(string masterPassword)
    {
        _paths = AppPaths.CreateDefault();
        _paths.EnsureDirectories();
        LogSetup.Configure(_paths);
        _dbFactory = new SqliteConnectionFactory(_paths.DbFile);
        new DatabaseMigrator(_dbFactory).MigrateAsync().GetAwaiter().GetResult();

        var vault = new VaultManager(new VaultConfigRepository(_dbFactory));
        try
        {
            vault.InitializeAsync(masterPassword).GetAwaiter().GetResult();
            Log.Information("CLI 初始化保险库完成");
            WriteToParentConsole("保险库已初始化（下次启动需在 GUI 输入主密码解锁）");
            Shutdown(0);
        }
        catch (VaultAlreadyInitializedException)
        {
            WriteToParentConsole("保险库已初始化，跳过");
            Shutdown(1);
        }
        catch (WeakMasterPasswordException)
        {
            WriteToParentConsole("主密码不符合强度策略（至少 8 位且不能是明显弱密码）");
            Shutdown(1);
        }
        finally
        {
            try
            {
                vault.Dispose();
            }
            catch
            {
                // 退出阶段清理异常忽略
            }

            LogSetup.Close();
        }
    }

    /// <summary>CLI：创建 Token（默认 Agent 权限，--scopes 可显式指定），明文写控制台；日志只记 Id 不记明文。</summary>
    private void CreateTokenCliAndExit(string name, string? scopesArg)
    {
        if (name.Length is < 1 or > 64)
        {
            WriteToParentConsole("用法: PasswordVault.exe --create-token <名称(1-64字符)> [--scopes vault:read,...]");
            Shutdown(1);
            return;
        }

        IReadOnlyList<string> scopes = ApiScopes.AgentDefaults;
        if (scopesArg is not null)
        {
            var requested = scopesArg
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            string[] known =
            [
                ApiScopes.Status, ApiScopes.Search, ApiScopes.Read, ApiScopes.Reveal,
                ApiScopes.Write, ApiScopes.Delete, ApiScopes.Admin,
            ];
            var unknown = requested
                .Where(s => !known.Contains(s, StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (requested.Count == 0 || unknown.Count > 0)
            {
                WriteToParentConsole(unknown.Count > 0
                    ? $"未知权限: {string.Join(", ", unknown)}（可用: {string.Join(", ", known)}）"
                    : "--scopes 不能为空");
                Shutdown(1);
                return;
            }

            scopes = requested;
        }

        _paths = AppPaths.CreateDefault();
        _paths.EnsureDirectories();
        LogSetup.Configure(_paths);
        _dbFactory = new SqliteConnectionFactory(_paths.DbFile);
        new DatabaseMigrator(_dbFactory).MigrateAsync().GetAwaiter().GetResult();

        var tokens = new ApiTokenService(_dbFactory);
        var (info, plainToken) = tokens.CreateAsync(
            name, scopes, null).GetAwaiter().GetResult();
        Log.Information("CLI 创建 Token {TokenId}（名称 {Name}，{ScopeCount} 项权限）",
            info.Id, name, scopes.Count);

        WriteToParentConsole(plainToken);
        LogSetup.Close();
        Shutdown(0);
    }

    private static void WriteToParentConsole(string message)
    {
        try
        {
            // WinExe 默认无控制台：附加到启动它的终端；双击启动时附加失败则静默
            if (AttachConsole(AttachParentProcess))
            {
                Console.Out.WriteLine(message);
                Console.Out.Flush();
            }
        }
        catch (Exception ex)
        {
            Log.Debug(ex, "控制台输出失败");
        }
    }

    private const int AttachParentProcess = -1;

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool AttachConsole(int dwProcessId);

    private static async Task SafeAuditAsync(
        PasswordVault.Infrastructure.Repositories.IAuditLogRepository audit,
        string actor,
        string action,
        string? recordId,
        string result)
    {
        try
        {
            await audit.InsertAsync(actor, action, recordId, result);
        }
        catch (Exception ex)
        {
            Log.Warning(ex, "审计日志写入失败");
        }
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (ThemeManager.Mode != AppThemeMode.System)
        {
            return;
        }

        if (e.Category is UserPreferenceCategory.Color or UserPreferenceCategory.General)
        {
            Dispatcher.Invoke(() => ThemeManager.Apply(AppThemeMode.System));
        }
    }

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock
            && _options?.Vault.LockOnSessionLock == true
            && _mainViewModel?.IsUnlocked == true)
        {
            Dispatcher.Invoke(() =>
            {
                _mainViewModel.Lock();
                Log.Information("Windows 锁屏，保险库已锁定");
            });
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Log.Information("PasswordVault 正在退出");
        try
        {
            _idleTimer?.Stop();
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _clipboard?.Dispose();
            // 不得在 UI 线程直接 GetResult：StopAsync 续体需线程池完成，
            // 放 Task.Run 里等待（无 UI 同步上下文）并设 3 秒上限，退出绝不卡死。
            try
            {
                if (_apiHost is not null)
                {
                    System.Threading.Tasks.Task.Run(() => _apiHost.StopAsync()).Wait(TimeSpan.FromSeconds(3));
                }
            }
            catch (AggregateException)
            {
                // 超时/停止异常在退出阶段忽略
            }
        }
        catch
        {
            // 退出阶段的 API 停止异常忽略
        }
        // 锁定并清零内存中的 DEK（规格书 5.4：程序退出触发锁定）
        try
        {
            _vault?.Dispose();
        }
        catch
        {
            // 退出阶段的保险库清理异常忽略
        }
        LogSetup.Close();
        _instance?.Dispose();
        base.OnExit(e);
    }
}
