using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace PasswordVault.Desktop;

/// <summary>
/// 全局快捷键（Ctrl+Shift+P 搜索 / L 锁定 / N 新增），改用低级键盘钩子（WH_KEYBOARD_LL）
/// 而不是 RegisterHotKey：后者是系统级独占，先注册者通吃——即使焦点在 VS Code 上，
/// VS Code 的窗口内 Ctrl+Shift+P 也收不到按键（用户实测：还是占用我的 VS Code 快捷键）。
/// 钩子可以按前台窗口仲裁：焦点在"已知使用该组合键"的软件（VS Code/常见编辑器/浏览器/
/// Windows Terminal）上时原样放行，优先响应其它软件的快捷键；其余场景 PasswordVault 吞键触发。
/// </summary>
public sealed class GlobalHotkeyService : IDisposable
{
    public const int HotkeySearch = 1;
    public const int HotkeyLock = 2;
    public const int HotkeyNew = 3;

    /// <summary>焦点在这些进程上时放行 Ctrl+Shift+P/L/N（它们各自把这些组合键用作窗口内快捷键）。</summary>
    private static readonly HashSet<string> KnownShortcutOwners = new(StringComparer.OrdinalIgnoreCase)
    {
        // 编辑器 / IDE
        "Code", "Code - Insiders", "Cursor", "Windsurf", "Trae", "Sublime_text",
        "Notepad++", "idea64", "WebStorm64", "PyCharm64", "Goland64", "Rider64", "devenv",
        // 浏览器（Ctrl+Shift+P 隐身/新窗口、Ctrl+Shift+N 等）
        "chrome", "msedge", "firefox", "opera", "brave", "vivaldi",
        // 终端（Ctrl+Shift+P 命令面板）
        "WindowsTerminal", "Tabby", "Watuan",
    };

    /// <summary>命中快捷键（参数=Hotkey* 常量），已在所有者 Dispatcher 上回调。</summary>
    public event Action<int>? HotkeyPressed;

    private const int WmKeyDown = 0x0100;
    private const int WmKeyUp = 0x0101;
    private const int WmSystemKeyDown = 0x0104;
    private const int WmSystemKeyUp = 0x0105;
    private const int VkControl = 0x11;
    private const int VkShift = 0x10;
    private const int LlkfInjected = 0x10;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    private readonly Dictionary<uint, int> _hotkeys = new()
    {
        [0x50] = HotkeySearch, // P
        [0x4C] = HotkeyLock,   // L
        [0x4E] = HotkeyNew,    // N
    };

    private LowLevelKeyboardProc? _proc;
    private IntPtr _hook;
    private Dispatcher? _owner;
    // keydown 被吞掉的键，其 keyup 也必须吞掉，否则前台应用会收到孤儿 keyup
    private uint _swallowVk = uint.MaxValue;

    public bool IsActive => _hook != IntPtr.Zero;

    /// <summary>进程名（不含 .exe）是否为已知快捷键使用者。静态可测。</summary>
    public static bool IsKnownShortcutOwner(string processName) => KnownShortcutOwners.Contains(processName);

    public void Start(Dispatcher owner)
    {
        if (_hook != IntPtr.Zero)
        {
            return;
        }

        _owner = owner;
        _proc = HandleKey; // 钩子回调生命周期内必须持有委托引用，否则被 GC
        _hook = SetWindowsHookEx(WdkKeyboard, _proc, IntPtr.Zero, 0);
    }

    public void Stop()
    {
        if (_hook == IntPtr.Zero)
        {
            return;
        }

        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _proc = null;
        _owner = null;
        _swallowVk = uint.MaxValue;
    }

    public void Dispose() => Stop();

    private IntPtr HandleKey(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var info = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            var msg = (int)wParam;
            var isDown = msg is WmKeyDown or WmSystemKeyDown;
            var isUp = msg is WmKeyUp or WmSystemKeyUp;

            if (isUp && info.vkCode == _swallowVk)
            {
                _swallowVk = uint.MaxValue;
                return (IntPtr)1;
            }

            if (isDown && (info.flags & LlkfInjected) == 0 &&
                _hotkeys.TryGetValue(info.vkCode, out var hotkeyId) &&
                ControlPressed() && ShiftPressed())
            {
                if (ShouldYieldToForeground())
                {
                    return CallNextHookEx(_hook, nCode, wParam, lParam); // 焦点软件优先
                }

                _swallowVk = info.vkCode;
                var dispatcher = _owner;
                dispatcher?.BeginInvoke(() => HotkeyPressed?.Invoke(hotkeyId));
                return (IntPtr)1;
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    private static bool ControlPressed() => (short)GetAsyncKeyState(VkControl) < 0;

    private static bool ShiftPressed() => (short)GetAsyncKeyState(VkShift) < 0;

    /// <summary>前台窗口属于"已知使用该组合键"的其它软件时让键。</summary>
    private static bool ShouldYieldToForeground()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero)
            {
                return false;
            }

            var pid = GetWindowThreadProcessId(hwnd, out var processId);
            if (pid == 0 || processId == 0 || processId == Environment.ProcessId)
            {
                return false; // 自己（PasswordVault 窗口）：照常触发
            }

            using var process = Process.GetProcessById((int)processId);
            return IsKnownShortcutOwner(process.MainModule?.ModuleName is string name
                ? Path.GetFileNameWithoutExtension(name)
                : string.Empty);
        }
        catch (Exception)
        {
            // 进程刚退出/无权限读模块名等：宁可让键，不打扰前台软件
            return true;
        }
    }

    private const int WdkKeyboard = 13;

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern int GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);
}
