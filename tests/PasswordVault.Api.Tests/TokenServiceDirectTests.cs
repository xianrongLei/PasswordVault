using PasswordVault.Core.Interfaces;
using PasswordVault.Core.Security;
using PasswordVault.Infrastructure.Database;
using PasswordVault.Infrastructure.Services;
using Xunit;

namespace PasswordVault.Api.Tests;

/// <summary>ApiTokenService 直接验证（隔离 HTTP 层）。</summary>
public class ApiTokenServiceDirectTests
{
    [Fact]
    public async Task 创建后验证_返回主体()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pv-tok-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var factory = new SqliteConnectionFactory(Path.Combine(dir, "vault.db"));
        await new DatabaseMigrator(factory).MigrateAsync();
        var service = new ApiTokenService(factory);

        var (info, plain) = await service.CreateAsync("t", [ApiScopes.Search], null);
        var principal = await service.ValidateAsync(plain);
        Assert.NotNull(principal);
        Assert.Equal("t", principal!.Name);
        Assert.Contains(ApiScopes.Search, principal.Scopes);

        var list = await service.ListAsync();
        Assert.Single(list);
    }

    [Fact]
    public async Task 过期Token在下次创建时自动清理()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pv-tok-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var factory = new SqliteConnectionFactory(Path.Combine(dir, "vault.db"));
        await new DatabaseMigrator(factory).MigrateAsync();
        var service = new ApiTokenService(factory);

        var past = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 10;
        await service.CreateAsync("expired-one", [ApiScopes.Search], past);
        await service.CreateAsync("fresh", [ApiScopes.Search], null);

        var list = await service.ListAsync();
        Assert.Equal(["fresh"], list.Select(t => t.Name));
    }

    [Fact]
    public async Task Token记录上限100_全活跃拒绝创建_已撤销的自动删除腾位()
    {
        var dir = Path.Combine(Path.GetTempPath(), "pv-tok-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var factory = new SqliteConnectionFactory(Path.Combine(dir, "vault.db"));
        await new DatabaseMigrator(factory).MigrateAsync();
        var service = new ApiTokenService(factory);

        for (var i = 0; i < 100; i++)
        {
            await service.CreateAsync($"t{i}", [ApiScopes.Search], null);
        }

        var full = await service.ListAsync();
        Assert.Equal(100, full.Count);

        // 全部有效仍满：拒绝创建而不是静默淘汰活跃 Token
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.CreateAsync("t101", [ApiScopes.Search], null));

        // 撤销一条后：下一次创建自动删除最旧的已撤销记录腾位，总数保持 100
        var oldest = full.OrderBy(t => t.CreatedAt).First();
        Assert.True(await service.RevokeAsync(oldest.Id));
        await service.CreateAsync("t101", [ApiScopes.Search], null);

        var after = await service.ListAsync();
        Assert.Equal(100, after.Count);
        Assert.DoesNotContain(after, t => t.Id == oldest.Id);
        Assert.Contains(after, t => t.Name == "t101");
    }
}
