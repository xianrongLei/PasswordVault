using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using PasswordVault.Api;
using PasswordVault.Core.Configuration;
using PasswordVault.Core.Interfaces;
using PasswordVault.Core.Models;
using PasswordVault.Core.Security;
using PasswordVault.Infrastructure.Database;
using PasswordVault.Infrastructure.KeyManagement;
using PasswordVault.Infrastructure.Repositories;
using PasswordVault.Infrastructure.Services;
using Xunit;

namespace PasswordVault.Api.Tests;

/// <summary>
/// 真实 Kestrel（随机端口）+ 临时数据库的端到端集成测试：
/// 认证、Scope、锁定语义、秘密响应头、Token 生命周期、Host 校验、端口冲突。
/// </summary>
public sealed class ApiFixture : IDisposable
{
    public const string MasterPassword = "Api-集成-测试-2026!";
    public const string SecretValue = "example-secret-勿入日志";

    public string Dir { get; }
    private readonly SqliteConnectionFactory _factory;
    private readonly AuditLogRepository _audit;

    public VaultManager Vault { get; }
    public PasswordService Passwords { get; }
    public ApiTokenService Tokens { get; }
    public ApiHost Host { get; }
    public HttpClient Client { get; }
    public string RecordId { get; }
    public string AdminToken { get; }
    public string SearchOnlyToken { get; }

    public ApiFixture()
    {
        var fastKdf = new KdfParameters { MemoryKiB = 1024, Iterations = 2, Parallelism = 1, HashLength = 32 };
        Dir = Path.Combine(Path.GetTempPath(), "pv-api-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Dir);
        _factory = new SqliteConnectionFactory(Path.Combine(Dir, "vault.db"));
        new DatabaseMigrator(_factory).MigrateAsync().GetAwaiter().GetResult();
        _audit = new AuditLogRepository(_factory);

        Vault = new VaultManager(new VaultConfigRepository(_factory), fastKdf);
        Vault.InitializeAsync(MasterPassword).GetAwaiter().GetResult();

        var passwordRepo = new PasswordRepository(_factory);
        Passwords = new PasswordService(Vault, passwordRepo, _audit);
        Tokens = new ApiTokenService(_factory);

        Host = new ApiHost(
            new ApiOptions { Port = 0 },
            Vault,
            Passwords,
            Tokens,
            lockVault: () => Vault.Lock(),
            audit: (actor, action, recordId, result) =>
                _audit.InsertAsync(actor, action, recordId, result).GetAwaiter().GetResult());

        Host.StartAsync().GetAwaiter().GetResult();
        if (!Host.IsRunning)
        {
            throw new InvalidOperationException("API 宿主启动失败: " + Host.StartError);
        }

        Client = new HttpClient { BaseAddress = new Uri(Host.BoundAddress!) };

        AdminToken = Tokens.CreateAsync("test-admin", ApiScopes.All, null)
            .GetAwaiter().GetResult().PlainToken;
        SearchOnlyToken = Tokens.CreateAsync("search-only", [ApiScopes.Search], null)
            .GetAwaiter().GetResult().PlainToken;

        RecordId = Passwords.CreateAsync(new PasswordRecord
        {
            Title = "生产服务器",
            UserName = "administrator",
            Password = SecretValue,
            Url = "https://192.168.1.111",
            Category = "服务器",
            Tags = ["生产环境", "Windows"],
            Notes = "主服务器管理账号",
        }).GetAwaiter().GetResult().Id;
    }

    public HttpRequestMessage Auth(string method, string path, string token, string? json = null)
    {
        var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (json is not null)
        {
            request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        }

        return request;
    }

    public void Dispose()
    {
        Host.StopAsync().GetAwaiter().GetResult();
        Vault.Dispose();
        Client.Dispose();
        try
        {
            Directory.Delete(Dir, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

public class ApiIntegrationTests : IClassFixture<ApiFixture>
{
    private readonly ApiFixture _fx;

    public ApiIntegrationTests(ApiFixture fixture) => _fx = fixture;

    private static async Task<(HttpStatusCode Status, string Raw)> Send(
        HttpClient client, HttpRequestMessage request)
    {
        using var response = await client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static string ErrorCode(string raw) =>
        JsonDocument.Parse(raw).RootElement.GetProperty("error").GetProperty("code").GetString()!;

    [Fact]
    public async Task 健康检查_无需Token()
    {
        var (status, raw) = await Send(_fx.Client, new HttpRequestMessage(HttpMethod.Get, "/api/v1/health"));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("ok", JsonDocument.Parse(raw).RootElement.GetProperty("data").GetProperty("status").GetString());
    }

    [Fact]
    public async Task 无Token_401_UNAUTHORIZED()
    {
        var (status, raw) = await Send(_fx.Client, new HttpRequestMessage(HttpMethod.Get, "/api/v1/search"));
        Assert.Equal(HttpStatusCode.Unauthorized, status);
        Assert.Equal("UNAUTHORIZED", ErrorCode(raw));
    }

    [Fact]
    public async Task 错误Token_401()
    {
        var (status, _) = await Send(_fx.Client,
            _fx.Auth("GET", "/api/v1/search", "not-a-real-token"));
        Assert.Equal(HttpStatusCode.Unauthorized, status);
    }

    [Fact]
    public async Task 搜索_返回结果且不含密码()
    {
        var (status, raw) = await Send(_fx.Client,
            _fx.Auth("GET", "/api/v1/search?q=生产", _fx.AdminToken));
        Assert.Equal(HttpStatusCode.OK, status);
        var search = JsonDocument.Parse(raw).RootElement;
        Assert.Equal("生产服务器", search.GetProperty("data")[0].GetProperty("title").GetString());
        Assert.Equal(1, search.GetProperty("meta").GetProperty("total").GetInt32());
        Assert.DoesNotContain(ApiFixture.SecretValue, raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 账号资料_不含密码字段()
    {
        var (status, raw) = await Send(_fx.Client,
            _fx.Auth("GET", $"/api/v1/passwords/{_fx.RecordId}", _fx.AdminToken));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("administrator", JsonDocument.Parse(raw).RootElement.GetProperty("data").GetProperty("username").GetString());
        Assert.DoesNotContain(ApiFixture.SecretValue, raw, StringComparison.Ordinal);
    }

    [Fact]
    public async Task 揭示密码_返回明文且禁止缓存()
    {
        using var response = await _fx.Client.SendAsync(
            _fx.Auth("POST", $"/api/v1/secrets/{_fx.RecordId}/reveal", _fx.AdminToken));
        var raw = await response.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(ApiFixture.SecretValue,
            JsonDocument.Parse(raw).RootElement.GetProperty("data").GetProperty("password").GetString());
        Assert.NotNull(response.Headers.CacheControl);
        Assert.True(response.Headers.CacheControl!.NoStore);
    }

    [Fact]
    public async Task 缺少reveal权限_403_FORBIDDEN()
    {
        var (status, raw) = await Send(_fx.Client,
            _fx.Auth("POST", $"/api/v1/secrets/{_fx.RecordId}/reveal", _fx.SearchOnlyToken));
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("FORBIDDEN", ErrorCode(raw));
    }

    [Fact]
    public async Task 锁定后_搜索返回423_VAULT_LOCKED()
    {
        _fx.Vault.Lock();
        try
        {
            var (status, raw) = await Send(_fx.Client,
                _fx.Auth("GET", "/api/v1/search", _fx.AdminToken));
            Assert.Equal(HttpStatusCode.Locked, status);
            Assert.Equal("VAULT_LOCKED", ErrorCode(raw));
        }
        finally
        {
            await _fx.Vault.UnlockAsync(ApiFixture.MasterPassword);
        }
    }

    [Fact]
    public async Task admin可调用锁定端点_普通Token被拒()
    {
        var (denied, _) = await Send(_fx.Client,
            _fx.Auth("POST", "/api/v1/vault/lock", _fx.SearchOnlyToken));
        Assert.Equal(HttpStatusCode.Forbidden, denied);

        var (status, _) = await Send(_fx.Client,
            _fx.Auth("POST", "/api/v1/vault/lock", _fx.AdminToken));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(PasswordVault.Core.Models.VaultState.Locked, _fx.Vault.State);

        await _fx.Vault.UnlockAsync(ApiFixture.MasterPassword);
    }

    [Fact]
    public async Task 状态端点_返回解锁状态()
    {
        var (status, raw) = await Send(_fx.Client,
            _fx.Auth("GET", "/api/v1/vault/status", _fx.AdminToken));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("unlocked", JsonDocument.Parse(raw).RootElement.GetProperty("data").GetProperty("state").GetString());
    }

    [Fact]
    public async Task API创建Token_返回明文且数据库只存哈希()
    {
        var (status, raw) = await Send(_fx.Client, _fx.Auth(
            "POST", "/api/v1/tokens", _fx.AdminToken,
            """{"name":"新Agent","scopes":["vault:search"],"expiresInDays":30}"""));
        Assert.Equal(HttpStatusCode.Created, status);
        var createdToken = JsonDocument.Parse(raw).RootElement.GetProperty("data");
        var plain = createdToken.GetProperty("token").GetString()!;
        Assert.Equal("新Agent", createdToken.GetProperty("name").GetString());
        Assert.True(plain.Length >= 43); // 256 bit base64url

        // 明文可用（哈希已入库）
        var principal = await _fx.Tokens.ValidateAsync(plain);
        Assert.NotNull(principal);
        Assert.Equal("新Agent", principal!.Name);
    }

    [Fact]
    public async Task 撤销Token_之后请求401()
    {
        var (info, plain) = await _fx.Tokens.CreateAsync("临时", [ApiScopes.Search], null);
        var (okBefore, _) = await Send(_fx.Client, _fx.Auth("GET", "/api/v1/search", plain));
        Assert.Equal(HttpStatusCode.OK, okBefore);

        Assert.True(await _fx.Tokens.RevokeAsync(info.Id));
        var (after, _) = await Send(_fx.Client, _fx.Auth("GET", "/api/v1/search", plain));
        Assert.Equal(HttpStatusCode.Unauthorized, after);
    }

    [Fact]
    public async Task 过期Token_验证失败()
    {
        var expired = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 10;
        var (_, plain) = await _fx.Tokens.CreateAsync("过期", [ApiScopes.Search], expired);
        Assert.Null(await _fx.Tokens.ValidateAsync(plain));
    }

    [Fact]
    public async Task Host头伪造_403_防DNSRebinding()
    {
        var request = _fx.Auth("GET", "/api/v1/health", "x");
        request.Headers.Host = "evil.example.com";
        var (status, _) = await Send(_fx.Client, request);
        Assert.Equal(HttpStatusCode.Forbidden, status);
    }

    [Fact]
    public async Task 不存在的记录_404()
    {
        var (status, raw) = await Send(_fx.Client,
            _fx.Auth("GET", "/api/v1/passwords/no-such-id", _fx.AdminToken));
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("NOT_FOUND", ErrorCode(raw));
    }

    [Fact]
    public async Task 写入流程_创建修改删除_只读Token被拒()
    {
        var (denied, _) = await Send(_fx.Client, _fx.Auth(
            "POST", "/api/v1/passwords", _fx.SearchOnlyToken,
            """{"title":"x","password":"y"}"""));
        Assert.Equal(HttpStatusCode.Forbidden, denied);

        var (created, raw) = await Send(_fx.Client, _fx.Auth(
            "POST", "/api/v1/passwords", _fx.AdminToken,
            """{"title":"新建条目","password":"pw-1","category":"测试"}"""));
        Assert.Equal(HttpStatusCode.Created, created);
        var id = JsonDocument.Parse(raw).RootElement.GetProperty("data").GetProperty("id").GetString()!;

        var (updated, _) = await Send(_fx.Client, _fx.Auth(
            "PUT", $"/api/v1/passwords/{id}", _fx.AdminToken,
            """{"title":"改名条目","password":"pw-2"}"""));
        Assert.Equal(HttpStatusCode.OK, updated);

        var (deleted, _) = await Send(_fx.Client,
            _fx.Auth("DELETE", $"/api/v1/passwords/{id}", _fx.AdminToken));
        Assert.Equal(HttpStatusCode.OK, deleted);
    }

    [Fact]
    public async Task 缺少必填字段_400_VALIDATION_ERROR()
    {
        var (status, raw) = await Send(_fx.Client, _fx.Auth(
            "POST", "/api/v1/passwords", _fx.AdminToken, """{"title":"","password":"x"}"""));
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("VALIDATION_ERROR", ErrorCode(raw));
    }

    [Fact]
    public async Task 分类与标签端点()
    {
        var (status, raw) = await Send(_fx.Client,
            _fx.Auth("GET", "/api/v1/categories", _fx.AdminToken));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("服务器", JsonDocument.Parse(raw).RootElement.GetProperty("data")
            .EnumerateArray().Select(e => e.GetString()));

        var (tagStatus, tagRaw) = await Send(_fx.Client,
            _fx.Auth("GET", "/api/v1/tags", _fx.AdminToken));
        Assert.Equal(HttpStatusCode.OK, tagStatus);
        Assert.Contains("生产环境", JsonDocument.Parse(tagRaw).RootElement.GetProperty("data")
            .EnumerateArray().Select(e => e.GetString()));
    }

    [Fact]
    public async Task 端口冲突_不静默换端口_记录StartError()
    {
        var realPort = new Uri(_fx.Host.BoundAddress!).Port;
        var second = new ApiHost(
            new ApiOptions { Port = realPort },
            _fx.Vault, _fx.Passwords, _fx.Tokens, () => { }, (_, _, _, _) => { });
        await second.StartAsync();
        try
        {
            Assert.False(second.IsRunning);
            Assert.Contains("已被占用", second.StartError);
        }
        finally
        {
            await second.StopAsync();
        }
    }

    [Fact]
    public async Task Token明文不落数据库文件()
    {
        // 用新建 Token 的明文扫描 vault.db*：哈希落库、明文绝不落库
        var (_, plain) = await _fx.Tokens.CreateAsync("扫描明文", [ApiScopes.Search], null);
        var needle = Encoding.UTF8.GetBytes(plain);
        foreach (var file in Directory.GetFiles(_fx.Dir, "vault.db*"))
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[stream.Length];
            stream.ReadExactly(bytes);
            Assert.True(bytes.AsSpan().IndexOf(needle) < 0, $"Token 明文出现在 {Path.GetFileName(file)}");
        }
    }

}
