using System.Threading;

namespace PasswordVault.Desktop;

/// <summary>
/// 单实例检测：Windows 本地命名 Mutex（仅当前登录会话可见，不跨终端会话）。
/// 前进程异常退出导致 Mutex 被遗弃时，新进程可接管所有权继续作为主实例。
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const string InstanceId = "4c1a6e9d-7b5f-4a2e-9d31-0f8e6a2b5c77";
    private const string MutexName = @"Local\PasswordVault.SingleInstance." + InstanceId;
    private const string ShowEventName = @"Local\PasswordVault.ShowWindow." + InstanceId;

    private readonly Mutex _mutex;
    private EventWaitHandle? _showEvent;
    private Thread? _listener;
    private volatile bool _stop;

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    /// <summary>尝试成为主实例。已有实例在运行时返回 null。</summary>
    public static SingleInstance? TryAcquire()
    {
        var createdNew = false;
        var mutex = new Mutex(initiallyOwned: true, MutexName, out createdNew);
        if (createdNew)
        {
            return new SingleInstance(mutex);
        }

        bool owned;
        try
        {
            owned = mutex.WaitOne(TimeSpan.Zero);
        }
        catch (AbandonedMutexException)
        {
            // 上一持有者异常退出，所有权已转移给本进程
            owned = true;
        }

        if (!owned)
        {
            mutex.Dispose();
            return null;
        }

        return new SingleInstance(mutex);
    }

    /// <summary>后台线程等待第二实例发来的“显示窗口”信号。</summary>
    public void StartShowListener(Action onShowRequested)
    {
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName, out _);
        _listener = new Thread(() =>
        {
            while (!_stop)
            {
                bool signaled;
                try
                {
                    signaled = _showEvent.WaitOne(TimeSpan.FromSeconds(1));
                }
                catch (ObjectDisposedException)
                {
                    break;
                }
                if (signaled && !_stop)
                {
                    onShowRequested();
                }
            }
        })
        {
            IsBackground = true,
            Name = "PasswordVault.ShowListener",
        };
        _listener.Start();
    }

    /// <summary>由第二实例调用：通知已运行实例显示窗口。</summary>
    public static void NotifyRunningInstance()
    {
        if (EventWaitHandle.TryOpenExisting(ShowEventName, out var ev))
        {
            try
            {
                ev.Set();
            }
            finally
            {
                ev.Dispose();
            }
        }
    }

    public void Dispose()
    {
        _stop = true;
        try
        {
            _listener?.Join(TimeSpan.FromSeconds(2));
        }
        catch
        {
            // 忽略线程合并超时
        }
        _showEvent?.Dispose();
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // 非本线程持有，忽略
        }
        _mutex.Dispose();
    }
}
