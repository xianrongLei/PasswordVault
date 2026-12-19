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
}
