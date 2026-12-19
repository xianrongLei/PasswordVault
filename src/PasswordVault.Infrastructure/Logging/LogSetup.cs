using PasswordVault.Infrastructure.Storage;
using Serilog;

namespace PasswordVault.Infrastructure.Logging;

/// <summary>
/// Serilog 初始化：按天滚动写入 logs\vault.log（UTF-8），保留 14 天。
/// 纪律：日志中禁止出现密码、主密码、API Token 明文、AES 密钥或密钥材料。
/// </summary>
public static class LogSetup
{
    public static void Configure(AppPaths paths)
    {
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .WriteTo.File(
                Path.Combine(paths.Logs, "vault.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                encoding: System.Text.Encoding.UTF8,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
    }

    public static void Close() => Log.CloseAndFlush();
}
