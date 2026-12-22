using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using PasswordVault.Core.Configuration;
using PasswordVault.Infrastructure.Storage;

namespace PasswordVault.Infrastructure.Configuration;

/// <summary>
/// 配置加载器：首次运行生成默认 appsettings.json（UTF-8），
/// 加载后做安全兜底：Host 强制回环、端口与超时范围校验。
/// </summary>
public static class ConfigLoader
{
    private static readonly JsonSerializerOptions SerializeOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static AppOptions Load(AppPaths paths)
    {
        paths.EnsureDirectories();

        if (!File.Exists(paths.ConfigFile))
        {
            WriteDefaultConfig(paths.ConfigFile);
        }

        var configuration = new ConfigurationBuilder()
            .AddJsonFile(paths.ConfigFile, optional: true, reloadOnChange: false)
            .Build();

        var options = new AppOptions();
        configuration.Bind(options);
        Sanitize(options);
        return options;
    }

    public static void WriteDefaultConfig(string file)
    {
        var json = JsonSerializer.Serialize(new AppOptions(), SerializeOptions);
        // File.WriteAllText 默认写 UTF-8（无 BOM），AddJsonFile 按 UTF-8 读取
        File.WriteAllText(file, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    /// <summary>保存配置（设置界面）：先兜底再序列化，UTF-8 无 BOM。</summary>
    public static void Save(string file, AppOptions options)
    {
        Sanitize(options);
        var json = JsonSerializer.Serialize(options, SerializeOptions);
        File.WriteAllText(file, json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    /// <summary>安全兜底：无论配置文件写了什么，第一版只允许回环地址与合法端口。</summary>
    private static void Sanitize(AppOptions options)
    {
        var host = (options.Api.Host ?? string.Empty).Trim();
        options.Api.Host = host is "127.0.0.1" or "localhost" ? host : "127.0.0.1";

        if (options.Api.Port is < 1 or > 65535)
        {
            options.Api.Port = 18765;
        }

        if (options.Vault.AutoLockMinutes is < 0 or > 1440)
        {
            // 0=永不锁定；上限 1440 分钟（24 小时），自定义输入越界回默认
            options.Vault.AutoLockMinutes = 15;
        }

        if (options.Clipboard.ClearAfterSeconds < 0)
        {
            options.Clipboard.ClearAfterSeconds = 30;
        }

        var theme = (options.Ui.Theme ?? string.Empty).Trim().ToLowerInvariant();
        options.Ui.Theme = theme is "light" or "dark" ? theme : "system";

        var language = (options.Ui.Language ?? string.Empty).Trim().ToLowerInvariant();
        options.Ui.Language = language is "zh" or "en" ? language : "system";
    }
}
