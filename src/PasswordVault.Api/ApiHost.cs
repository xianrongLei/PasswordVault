using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PasswordVault.Core.Configuration;
using PasswordVault.Core.Interfaces;
using PasswordVault.Core.Models;

namespace PasswordVault.Api;

/// <summary>API 侧审计事件回调（由宿主写入 audit_logs；禁止携带秘密值，规格书 4.4）。</summary>
public delegate void AuditEvent(string actor, string action, string? recordId, string result);

/// <summary>
/// 本地 HTTP API 宿主（Kestrel + Minimal API，规格书 8）。
/// 只监听回环地址；Host 头校验防 DNS Rebinding；Bearer Token + Scope 授权；
/// 认证失败与秘密读取限流；秘密响应 Cache-Control: no-store。
/// 端口冲突不静默换端口：StartError 记录原因，GUI 继续可用（规格书 12.1）。
/// </summary>
public sealed class ApiHost
{
    private const long MaxRequestBodyBytes = 64 * 1024;
    private const string PrincipalItem = "PasswordVault.Principal";

    private readonly ApiOptions _options;
    private readonly IVaultManager _vault;
    private readonly IPasswordService _passwords;
    private readonly IApiTokenService _tokens;
    private readonly Action _lockVault;
    private readonly AuditEvent _audit;
    private readonly Action<Exception, string>? _onError;
    private WebApplication? _app;

    public ApiHost(
        ApiOptions options,
        IVaultManager vault,
        IPasswordService passwords,
        IApiTokenService tokens,
        Action lockVault,
        AuditEvent audit,
        Action<Exception, string>? onError = null)
    {
        // 规格书 8.8-1：第一版只允许回环监听
        if (options.Host is not ("127.0.0.1" or "localhost"))
        {
            throw new ArgumentException("HTTP API 第一版只允许监听回环地址", nameof(options));
        }

        if (options.Enabled)
        {
            ArgumentNullException.ThrowIfNull(vault);
            ArgumentNullException.ThrowIfNull(passwords);
            ArgumentNullException.ThrowIfNull(tokens);
            ArgumentNullException.ThrowIfNull(lockVault);
            ArgumentNullException.ThrowIfNull(audit);
        }

        _options = options;
        _vault = vault;
        _passwords = passwords;
        _tokens = tokens;
        _lockVault = lockVault;
        _audit = audit;
        _onError = onError;
    }

    public bool IsRunning { get; private set; }

    /// <summary>启动失败原因（null = 无异常）。端口冲突时不自动更换端口。</summary>
    public string? StartError { get; private set; }

    public string Address => $"http://{_options.Host}:{_options.Port}";

    /// <summary>实际绑定地址（Port=0 时供测试解析随机端口）。</summary>
    public string? BoundAddress { get; private set; }

    public async Task StartAsync(CancellationToken cancellationToken = default)
    {
        if (!_options.Enabled || IsRunning)
        {
            return;
        }

        StartError = null;
        WebApplication? app = null;
        try
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                EnvironmentName = Environments.Production,
            });
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k =>
            {
                // 规格书 8.8-8：严格请求体大小限制
                k.Limits.MaxRequestBodySize = MaxRequestBodyBytes;
                var address = _options.Host == "localhost" ? IPAddress.Loopback : IPAddress.Parse(_options.Host);
                k.Listen(address, _options.Port);
            });
            builder.Services.AddRateLimiter(limiter =>
            {
                limiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
                limiter.OnRejected = async (context, token) =>
                {
                    await ApiJson.WriteAsync(
                        context.HttpContext, 429,
                        ApiJson.ErrorBody(ErrorCodes.RateLimited, "请求过于频繁"), token);
                };
                // 规格书 8.8-6：普通 API 与秘密读取分别限流
                limiter.AddFixedWindowLimiter("api", o =>
                {
                    o.PermitLimit = 120;
                    o.Window = TimeSpan.FromMinutes(1);
                    o.QueueLimit = 0;
                });
                limiter.AddFixedWindowLimiter("reveal", o =>
                {
                    o.PermitLimit = 30;
                    o.Window = TimeSpan.FromMinutes(1);
                    o.QueueLimit = 0;
                });
            });

            app = builder.Build();
            ConfigurePipeline(app);
            // ConfigureAwait(false)：宿主可能在 UI 线程同步等待（退出路径），续体不得回调度器
            await app.StartAsync(cancellationToken).ConfigureAwait(false);

            var feature = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>();
            BoundAddress = feature?.Addresses.FirstOrDefault();
            _app = app;
            IsRunning = true;
        }
        catch (Exception ex)
        {
            // 端口占用等启动失败：记录原因、保持 GUI 可用（规格书 12.1）
            StartError = ex is IOException
                ? $"端口 {_options.Port} 已被占用或不可用: {ex.Message}"
                : ex.Message;
            IsRunning = false;
            BoundAddress = null;
            if (app is not null)
            {
                try
                {
                    await app.StopAsync(CancellationToken.None).ConfigureAwait(false);
                    await app.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception)
                {
                    // 清理失败忽略
                }
            }
        }
    }

    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (_app is null)
        {
            IsRunning = false;
            return;
        }

        var app = _app;
        _app = null;
        IsRunning = false;
        BoundAddress = null;
        // ConfigureAwait(false)：OnExit 在 UI 线程同步等待停止，续体回调度器会死锁（退出无效）
        await app.StopAsync(cancellationToken).ConfigureAwait(false);
        await app.DisposeAsync().ConfigureAwait(false);
    }

    private void ConfigurePipeline(WebApplication app)
    {
        // 规格书 8.8-2/-7：Host 头校验（防 DNS Rebinding）+ 敏感响应禁止缓存
        app.Use(async (ctx, next) =>
        {
            var host = ctx.Request.Host.Host;
            if (host.Length == 0 || host is not ("localhost" or "127.0.0.1" or "[::1]" or "::1"))
            {
                await ApiJson.WriteAsync(
                    ctx, StatusCodes.Status403Forbidden,
                    ApiJson.ErrorBody(ErrorCodes.Forbidden, "无效的 Host 头"));
                return;
            }

            if (ctx.Request.Path.StartsWithSegments("/api"))
            {
                ctx.Response.Headers.CacheControl = "no-store";
            }

            await next();
        });

        app.UseRateLimiter();

        // Bearer Token 认证（/health 匿名；RequireAuthentication=false 时授予全部权限）
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path;
            if (!path.StartsWithSegments("/api/v1") || path == "/api/v1/health")
            {
                await next();
                return;
            }

            if (!_options.RequireAuthentication)
            {
                ctx.Items[PrincipalItem] = new ApiTokenPrincipal("anonymous", "anonymous", ApiScopes.All);
                await next();
                return;
            }

            var header = ctx.Request.Headers.Authorization.ToString();
            const string prefix = "Bearer ";
            if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                await ApiJson.WriteAsync(
                    ctx, StatusCodes.Status401Unauthorized,
                    ApiJson.ErrorBody(ErrorCodes.Unauthorized, "缺少 Bearer Token"));
                return;
            }

            var principal = await _tokens.ValidateAsync(header[prefix.Length..].Trim(), ctx.RequestAborted);
            if (principal is null)
            {
                _audit("unknown", "api.auth", null, "failure");
                await ApiJson.WriteAsync(
                    ctx, StatusCodes.Status401Unauthorized,
                    ApiJson.ErrorBody(ErrorCodes.Unauthorized, "Token 无效、已撤销或已过期"));
                return;
            }

            ctx.Items[PrincipalItem] = principal;
            await next();
        });

        var api = app.MapGroup("/api/v1").RequireRateLimiting("api");

        // 健康检查：只返回非敏感信息（规格书 8.2）
        api.MapGet("/health", () => ApiJson.Ok(new
        {
            status = "ok",
            service = "PasswordVault",
            version = typeof(ApiHost).Assembly.GetName().Version?.ToString() ?? "1.0.0",
        }));

        api.MapGet("/vault/status", (HttpContext ctx) => Guard(ctx, ApiScopes.Status, () =>
        {
            var state = _vault.State;
            return ApiJson.Ok(new
            {
                state = StateName(state),
                initialized = state != VaultState.NotInitialized,
                unlocked = state == VaultState.Unlocked,
            });
        }));

        api.MapGet("/search", async (HttpContext ctx, string? q, string? category, string? tag, bool? favorites) =>
            await GuardAsync(ctx, ApiScopes.Search, async () =>
            {
                var list = await _passwords.ListAsync(q, category, tag, favorites == true, ctx.RequestAborted);
                return ApiJson.Ok(
                    list.Select(ToSearchDto).ToList(),
                    new { total = list.Count });
            }));

        api.MapGet("/passwords/{id}", async (HttpContext ctx, string id) =>
            await GuardAsync(ctx, ApiScopes.Read, async () =>
            {
                var record = await _passwords.GetAsync(id, ctx.RequestAborted);
                return ApiJson.Ok(ToInfoDto(record));
            }));

        // 秘密读取：更严限流 + 每次审计（规格书 8.5）；密码绝不写日志、绝不经 URL 传递
        api.MapPost("/secrets/{id}/reveal", async (HttpContext ctx, string id) =>
            await GuardAsync(ctx, ApiScopes.Reveal, async () =>
            {
                var record = await _passwords.GetAsync(id, ctx.RequestAborted);
                _audit(Principal(ctx).Name, "api.reveal", id, "success");
                return ApiJson.Ok(new { password = record.Password });
            })).RequireRateLimiting("reveal");

        api.MapPost("/passwords", async (HttpContext ctx, RecordBody body) =>
            await GuardAsync(ctx, ApiScopes.Write, async () =>
            {
                var record = NewFromBody(body);
                var created = await _passwords.CreateAsync(record, ctx.RequestAborted);
                return ApiJson.Ok(ToInfoDto(created), statusCode: 201);
            }));

        api.MapPut("/passwords/{id}", async (HttpContext ctx, string id, RecordBody body) =>
            await GuardAsync(ctx, ApiScopes.Write, async () =>
            {
                var existing = await _passwords.GetAsync(id, ctx.RequestAborted);
                ApplyBody(existing, body);
                var updated = await _passwords.UpdateAsync(existing, ctx.RequestAborted);
                return ApiJson.Ok(ToInfoDto(updated));
            }));

        api.MapDelete("/passwords/{id}", async (HttpContext ctx, string id) =>
            await GuardAsync(ctx, ApiScopes.Delete, async () =>
            {
                var removed = await _passwords.DeleteAsync(id, ctx.RequestAborted);
                if (!removed)
                {
                    return ApiJson.Fail(404, ErrorCodes.NotFound, "记录不存在");
                }

                return ApiJson.Ok(new { deleted = id });
            }));

        // 注意：单参数 (HttpContext) → Task 的 lambda 会绑定到 RequestDelegate 重载而丢弃 IResult，
        // 因此这两个端点显式带 CancellationToken 参数（同时满足请求取消，规格书 12.4）
        api.MapGet("/categories", async (HttpContext ctx, CancellationToken ct) =>
            await GuardAsync(ctx, ApiScopes.Search, async () =>
                ApiJson.Ok(await _passwords.ListCategoriesAsync(ct))));

        api.MapGet("/tags", async (HttpContext ctx, CancellationToken ct) =>
            await GuardAsync(ctx, ApiScopes.Search, async () =>
                ApiJson.Ok(await _passwords.ListTagsAsync(ct))));

        api.MapPost("/vault/lock", (HttpContext ctx) => Guard(ctx, ApiScopes.Admin, () =>
        {
            _lockVault();
            _audit(Principal(ctx).Name, "api.lock", null, "success");
            return ApiJson.Ok(new { state = "locked" });
        }));

        api.MapGet("/tokens", async (HttpContext ctx) =>
            await GuardAsync(ctx, ApiScopes.Admin, async () =>
            {
                var tokens = await _tokens.ListAsync(ctx.RequestAborted);
                return ApiJson.Ok(tokens.Select(t => new
                {
                    id = t.Id,
                    name = t.Name,
                    scopes = t.Scopes,
                    createdAt = t.CreatedAt,
                    lastUsedAt = t.LastUsedAt,
                    expiresAt = t.ExpiresAt,
                    revoked = t.Revoked,
                    expired = t.IsExpired(DateTimeOffset.UtcNow.ToUnixTimeSeconds()),
                }).ToList());
            }));

        // 创建 Token：明文只在响应中出现一次（规格书 8.7）
        api.MapPost("/tokens", async (HttpContext ctx, TokenBody body) =>
            await GuardAsync(ctx, ApiScopes.Admin, async () =>
            {
                var scopes = body.Scopes is { Count: > 0 }
                    ? body.Scopes
                    : ApiScopes.AgentDefaults.ToList();
                long? expiresAt = body.ExpiresInDays is int days and > 0
                    ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (days * 86400L)
                    : null;
                var (info, plain) = await _tokens.CreateAsync(
                    body.Name ?? string.Empty, scopes, expiresAt, ctx.RequestAborted);
                _audit(Principal(ctx).Name, "api.token.create", info.Id, "success");
                return ApiJson.Ok(
                    new
                    {
                        id = info.Id,
                        name = info.Name,
                        scopes = info.Scopes,
                        expiresAt = info.ExpiresAt,
                        token = plain,
                    },
                    statusCode: 201);
            }));

        api.MapDelete("/tokens/{id}", async (HttpContext ctx, string id) =>
            await GuardAsync(ctx, ApiScopes.Admin, async () =>
            {
                var revoked = await _tokens.RevokeAsync(id, ctx.RequestAborted);
                if (!revoked)
                {
                    return ApiJson.Fail(404, ErrorCodes.NotFound, "Token 不存在");
                }

                _audit(Principal(ctx).Name, "api.token.revoke", id, "success");
                return ApiJson.Ok(new { revoked = id });
            }));
    }

    // ---- 授权与异常处理骨架 ----

    private ApiTokenPrincipal Principal(HttpContext ctx) =>
        ctx.Items[PrincipalItem] as ApiTokenPrincipal ?? new ApiTokenPrincipal("anonymous", "anonymous", []);

    private IResult? Deny(HttpContext ctx, string scope) =>
        Principal(ctx).HasScope(scope)
            ? null
            : ApiJson.Fail(403, ErrorCodes.Forbidden, $"缺少权限 {scope}");

    private IResult Guard(HttpContext ctx, string scope, Func<IResult> action)
    {
        if (Deny(ctx, scope) is { } deny)
        {
            return deny;
        }

        try
        {
            return action();
        }
        catch (Exception ex)
        {
            Report(ex);
            return ApiJson.FromException(ex);
        }
    }

    private async Task<IResult> GuardAsync(HttpContext ctx, string scope, Func<Task<IResult>> action)
    {
        if (Deny(ctx, scope) is { } deny)
        {
            return deny;
        }

        try
        {
            return await action();
        }
        catch (Exception ex)
        {
            Report(ex);
            return ApiJson.FromException(ex);
        }
    }

    private void Report(Exception ex)
    {
        try
        {
            _onError?.Invoke(ex, "API 请求处理异常");
        }
        catch (Exception)
        {
            // 日志回调失败不影响响应
        }
    }

    private static string StateName(VaultState state) => state switch
    {
        VaultState.NotInitialized => "not_initialized",
        VaultState.Locked => "locked",
        VaultState.Unlocked => "unlocked",
        _ => "unknown",
    };

    // ---- DTO 映射：搜索/资料响应绝不含密码字段（规格书 8.3/8.4） ----

    private static object ToSearchDto(RecordMetadata m) => new
    {
        id = m.Id,
        title = m.Title,
        username = m.UserName,
        url = m.Url,
        category = m.Category,
        tags = m.Tags,
    };

    private static object ToInfoDto(PasswordRecord r) => new
    {
        id = r.Id,
        title = r.Title,
        username = r.UserName,
        url = r.Url,
        category = r.Category,
        tags = r.Tags,
        notes = r.Notes,
        favorite = r.Favorite,
        customFields = r.CustomFields,
        createdAt = r.CreatedAt,
        updatedAt = r.UpdatedAt,
    };

    private static PasswordRecord NewFromBody(RecordBody body)
    {
        if (string.IsNullOrWhiteSpace(body.Title))
        {
            throw new ArgumentException("title 不能为空");
        }

        if (string.IsNullOrEmpty(body.Password))
        {
            throw new ArgumentException("password 不能为空");
        }

        var record = new PasswordRecord
        {
            Title = body.Title.Trim(),
            UserName = body.UserName?.Trim() ?? string.Empty,
            Password = body.Password,
            Url = body.Url?.Trim() ?? string.Empty,
            Notes = body.Notes ?? string.Empty,
            Category = body.Category?.Trim() ?? string.Empty,
            Tags = body.Tags ?? [],
            CustomFields = body.CustomFields ?? [],
            Favorite = body.Favorite,
        };
        return record;
    }

    private static void ApplyBody(PasswordRecord existing, RecordBody body)
    {
        if (string.IsNullOrWhiteSpace(body.Title))
        {
            throw new ArgumentException("title 不能为空");
        }

        existing.Title = body.Title.Trim();
        existing.UserName = body.UserName?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(body.Password))
        {
            existing.Password = body.Password;
        }

        existing.Url = body.Url?.Trim() ?? string.Empty;
        existing.Notes = body.Notes ?? string.Empty;
        existing.Category = body.Category?.Trim() ?? string.Empty;
        existing.Tags = body.Tags ?? existing.Tags;
        existing.CustomFields = body.CustomFields ?? existing.CustomFields;
        existing.Favorite = body.Favorite;
    }
}

/// <summary>记录写入请求体（POST/PUT /passwords）。</summary>
public sealed class RecordBody
{
    public string? Title { get; set; }
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string? Url { get; set; }
    public string? Notes { get; set; }
    public string? Category { get; set; }
    public List<string>? Tags { get; set; }
    public Dictionary<string, string>? CustomFields { get; set; }
    public bool Favorite { get; set; }
}

/// <summary>Token 创建请求体（POST /tokens）。</summary>
public sealed class TokenBody
{
    public string? Name { get; set; }
    public List<string>? Scopes { get; set; }
    public int? ExpiresInDays { get; set; }
}
