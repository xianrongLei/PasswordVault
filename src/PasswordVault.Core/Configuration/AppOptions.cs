namespace PasswordVault.Core.Configuration;

/// <summary>
/// 应用配置根模型，对应 %LOCALAPPDATA%\PasswordVault\config\appsettings.json。
/// 配置文件只允许保存普通配置，禁止保存主密码、DEK 或 API Token 明文。
/// </summary>
public sealed class AppOptions
{
    public ApiOptions Api { get; set; } = new();
    public VaultOptions Vault { get; set; } = new();
    public ClipboardOptions Clipboard { get; set; } = new();
    public StartupOptions Startup { get; set; } = new();
    public UiOptions Ui { get; set; } = new();
    public HotkeyOptions Hotkeys { get; set; } = new();
}

/// <summary>本地 HTTP API 配置（规格书 8.1）。第一版只允许监听回环地址。</summary>
public sealed class ApiOptions
{
    public bool Enabled { get; set; } = true;

    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = 18765;

    public bool RequireAuthentication { get; set; } = true;
}

/// <summary>保险库行为配置。</summary>
public sealed class VaultOptions
{
    /// <summary>空闲自动锁定时间（分钟）；0 表示永不自动锁定（不推荐）。</summary>
    public int AutoLockMinutes { get; set; } = 15;

    /// <summary>Windows 锁屏（会话锁定）时自动锁定保险库（规格书 12.2，默认开启）。</summary>
    public bool LockOnSessionLock { get; set; } = true;
}

/// <summary>剪贴板配置。</summary>
public sealed class ClipboardOptions
{
    /// <summary>复制密码后自动尝试清除的秒数。</summary>
    public int ClearAfterSeconds { get; set; } = 30;
}

/// <summary>启动配置。</summary>
public sealed class StartupOptions
{
    /// <summary>是否在当前 Windows 用户登录时自动启动（任务计划程序实现）。</summary>
    public bool Autostart { get; set; } = true;
}

/// <summary>界面外观配置。</summary>
public sealed class UiOptions
{
    /// <summary>主题：system（跟随 Windows）/ light / dark。</summary>
    public string Theme { get; set; } = "system";

    /// <summary>界面语言：system（跟随系统 UI 语言）/ zh / en。</summary>
    public string Language { get; set; } = "system";
}

/// <summary>
/// 全局快捷键配置。RegisterHotKey 是系统级独占：注册后其它软件（如 VS Code 的
/// Ctrl+Shift+P 命令面板）就收不到这组按键，因此默认关闭，由用户在设置页显式开启。
/// 关闭时在 PasswordVault 窗口内仍可用（窗口内快捷键不受此开关影响）。
/// </summary>
public sealed class HotkeyOptions
{
    /// <summary>是否启用全局快捷键（Ctrl+Shift+P 搜索 / L 锁定 / N 新增，低级键盘钩子实现）。
    /// 默认开启：焦点在已知使用这些组合键的软件（VS Code/编辑器/浏览器/终端）上时
    /// 自动放行给该软件，其余场景由 PasswordVault 响应。</summary>
    public bool GlobalEnabled { get; set; } = true;
}
