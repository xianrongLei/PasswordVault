using PasswordVault.Api;
using PasswordVault.Core.Configuration;

namespace PasswordVault.Api.Tests;

public class ApiHostTests
{
    [Fact]
    public void 非回环地址被拒绝()
    {
        Assert.Throws<ArgumentException>(() => new ApiHost(
            new ApiOptions { Host = "0.0.0.0" },
            null!, null!, null!, () => { }, (_, _, _, _) => { }));
    }

    [Fact]
    public async Task 禁用时不启动监听()
    {
        var host = new ApiHost(
            new ApiOptions { Enabled = false },
            null!, null!, null!, () => { }, (_, _, _, _) => { });

        await host.StartAsync();

        Assert.False(host.IsRunning);
        Assert.Null(host.StartError);
        Assert.Equal("http://127.0.0.1:18765", host.Address);
        await host.StopAsync();
    }
}
