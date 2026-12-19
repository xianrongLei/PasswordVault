using System.Text;
using PasswordVault.Core.Models;
using PasswordVault.Core.Security;
using PasswordVault.Infrastructure.Database;
using PasswordVault.Infrastructure.KeyManagement;
using PasswordVault.Infrastructure.Repositories;
using PasswordVault.Infrastructure.Services;

namespace PasswordVault.Security.Tests;

/// <summary>
/// 阶段 3 业务服务集成测试夹具：临时目录建库 + 迁移 + 初始化保险库，
/// 组装与 Desktop 宿主相同的服务链（低参数 KDF 提速，算法行为一致）。
/// </summary>
public abstract class ServiceTestBase : IDisposable
{
    protected const string MasterPassword = "Sup3r-Secret-主密码-2026!";

    protected static readonly KdfParameters FastKdf = new()
    {
        MemoryKiB = 1024,
        Iterations = 2,
        Parallelism = 1,
        HashLength = 32,
    };

    protected readonly string Dir;
    protected readonly SqliteConnectionFactory Factory;
    protected readonly VaultManager Vault;
    protected readonly PasswordRepository Passwords;
    protected readonly PasswordService Service;
    protected readonly ImportService Import;
    protected readonly BackupService Backup;

    protected ServiceTestBase()
    {
        Dir = Path.Combine(Path.GetTempPath(), "pv-svc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Dir);
        Factory = new SqliteConnectionFactory(Path.Combine(Dir, "vault.db"));
        new DatabaseMigrator(Factory).MigrateAsync().GetAwaiter().GetResult();

        Vault = new VaultManager(new VaultConfigRepository(Factory), FastKdf);
        Vault.InitializeAsync(MasterPassword).GetAwaiter().GetResult();

        Passwords = new PasswordRepository(Factory);
        var audit = new AuditLogRepository(Factory);
        Service = new PasswordService(Vault, Passwords, audit);
        Import = new ImportService(Vault, Passwords, Service, audit);
        Backup = new BackupService(Vault, Passwords, Service, audit, FastKdf);
    }

    protected static PasswordRecord NewRecord(
        string title,
        string pwd,
        string userName = "",
        string url = "",
        string notes = "",
        string category = "",
        string[]? tags = null,
        bool favorite = false) => new PasswordRecord()
        {
            Title = title,
            Password = pwd,
            UserName = userName,
            Url = url,
            Notes = notes,
            Category = category,
            Tags = tags?.ToList() ?? [],
            Favorite = favorite,
        };

    /// <summary>扫描 vault.db* 原始字节是否含指定文本（明文泄漏检查）。</summary>
    protected bool DbContains(string text)
    {
        var needle = Encoding.UTF8.GetBytes(text);
        foreach (var file in Directory.GetFiles(Dir, "vault.db*"))
        {
            using var stream = new FileStream(
                file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            if (bytes.AsSpan().IndexOf(needle) >= 0)
            {
                return true;
            }
        }

        return false;
    }

    public void Dispose()
    {
        Vault.Dispose();
        try
        {
            Directory.Delete(Dir, recursive: true);
        }
        catch (IOException)
        {
            // 连接池句柄未即时释放时忽略临时目录清理失败
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
