using PasswordVault.Core.Exceptions;

namespace PasswordVault.Security.Tests;

/// <summary>密码记录 CRUD、收藏、分类标签与搜索索引行为（规格书 6.1/6.2）。</summary>
public sealed class PasswordServiceTests : ServiceTestBase
{
    [Fact]
    public async Task 创建后完整字段可原样取回()
    {
        var created = await Service.CreateAsync(NewRecord(
            "GitHub 账号", "Gh-密码-Pass!2026", "octocat", "https://github.com",
            "双因素已开启", "开发", ["代码", "账号"]));

        var fetched = await Service.GetAsync(created.Id);

        Assert.Equal("GitHub 账号", fetched.Title);
        Assert.Equal("Gh-密码-Pass!2026", fetched.Password);
        Assert.Equal("octocat", fetched.UserName);
        Assert.Equal("https://github.com", fetched.Url);
        Assert.Equal("双因素已开启", fetched.Notes);
        Assert.Equal("开发", fetched.Category);
        Assert.Equal(["代码", "账号"], fetched.Tags);
        Assert.True(fetched.CreatedAt > 0);
        Assert.Equal(fetched.CreatedAt, fetched.UpdatedAt);
    }

    [Fact]
    public async Task 数据库文件不含密码与标题明文()
    {
        await Service.CreateAsync(NewRecord("唯一标题-XYZ", "唯一密码-ABC-9000"));

        Assert.False(DbContains("唯一密码-ABC-9000"));
        Assert.False(DbContains("唯一标题-XYZ"));
    }

    [Fact]
    public async Task 更新保留创建时间并修改内容()
    {
        var created = await Service.CreateAsync(NewRecord("旧标题", "密码A-12345678"));
        var originalCreated = created.CreatedAt;

        created.Title = "新标题";
        created.Password = "密码B-87654321";
        var updated = await Service.UpdateAsync(created);

        Assert.Equal(originalCreated, updated.CreatedAt);
        Assert.True(updated.UpdatedAt >= originalCreated);

        var fetched = await Service.GetAsync(created.Id);
        Assert.Equal("新标题", fetched.Title);
        Assert.Equal("密码B-87654321", fetched.Password);
    }

    [Fact]
    public async Task 更新与获取不存在的记录抛KeyNotFound()
    {
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Service.GetAsync("不存在"));
        await Assert.ThrowsAsync<KeyNotFoundException>(
            () => Service.UpdateAsync(NewRecord("标题", "密码-12345678")));
    }

    [Fact]
    public async Task 空标题或空密码被拒绝()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Service.CreateAsync(NewRecord("", "密码-12345678")));
        await Assert.ThrowsAsync<ArgumentException>(() => Service.CreateAsync(NewRecord("标题", "")));
    }

    [Fact]
    public async Task 删除后取不到且重复删除返回false()
    {
        var created = await Service.CreateAsync(NewRecord("待删", "密码-12345678"));

        Assert.True(await Service.DeleteAsync(created.Id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Service.GetAsync(created.Id));
        Assert.False(await Service.DeleteAsync(created.Id));
    }

    [Fact]
    public async Task 批量删除返回条数且条目全部消失()
    {
        var a = await Service.CreateAsync(NewRecord("批删A", "密码A-12345678"));
        var b = await Service.CreateAsync(NewRecord("批删B", "密码B-12345678"));
        var keep = await Service.CreateAsync(NewRecord("保留C", "密码C-12345678"));

        var deleted = await Service.DeleteManyAsync([a.Id, b.Id, "不存在的id"]);

        Assert.Equal(2, deleted);
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Service.GetAsync(a.Id));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => Service.GetAsync(b.Id));
        Assert.Equal("保留C", (await Service.GetAsync(keep.Id)).Title);
        Assert.Equal(1, await Service.CountAsync());
    }

    [Fact]
    public async Task 收藏切换影响收藏列表()
    {
        var created = await Service.CreateAsync(NewRecord("收藏测试", "密码-12345678"));

        Assert.Empty(await Service.ListAsync(favoritesOnly: true));
        Assert.True(await Service.ToggleFavoriteAsync(created.Id));
        var favorites = await Service.ListAsync(favoritesOnly: true);
        Assert.Single(favorites);
        Assert.Equal(created.Id, favorites[0].Id);

        await Service.ToggleFavoriteAsync(created.Id);
        Assert.Empty(await Service.ListAsync(favoritesOnly: true));
    }

    [Fact]
    public async Task 搜索不区分大小写且匹配标题用户名URL标签()
    {
        await Service.CreateAsync(NewRecord("GitHub 账号", "密码A-12345678", userName: "octocat"));
        await Service.CreateAsync(NewRecord("邮箱", "密码B-12345678", url: "https://mail.qq.com"));
        await Service.CreateAsync(NewRecord("备份机", "密码C-12345678", tags: ["NAS"]));

        Assert.Single(await Service.ListAsync(search: "github"));
        Assert.Single(await Service.ListAsync(search: "OCTOCAT"));
        Assert.Single(await Service.ListAsync(search: "qq.com"));
        Assert.Single(await Service.ListAsync(search: "nas"));
        Assert.Empty(await Service.ListAsync(search: "不存在的关键字"));
    }

    [Fact]
    public async Task 搜索不命中密码内容()
    {
        await Service.CreateAsync(NewRecord("普通标题", "绝密ZzUnique-12345678"));

        Assert.Empty(await Service.ListAsync(search: "ZzUnique"));
    }

    [Fact]
    public async Task 标题命中的排序优先于备注命中()
    {
        await Service.CreateAsync(NewRecord("NetEase 音乐", "密码A-12345678", notes: "无关"));
        await Service.CreateAsync(NewRecord("邮箱", "密码B-12345678", notes: "提到 NetEase 公司"));

        var results = await Service.ListAsync(search: "NetEase");

        Assert.Equal(2, results.Count);
        Assert.Equal("NetEase 音乐", results[0].Title);
    }

    [Fact]
    public async Task 搜索结果不包含密码字段()
    {
        var created = await Service.CreateAsync(NewRecord("搜索可见性", "密码X-12345678"));

        var results = await Service.ListAsync(search: "可见性");

        var json = System.Text.Json.JsonSerializer.Serialize(results);
        Assert.DoesNotContain("密码X-12345678", json);
        Assert.Equal(created.Id, results[0].Id);
    }

    [Fact]
    public async Task 分类与标签聚合去重()
    {
        await Service.CreateAsync(NewRecord("A", "密码A-12345678", category: "工作", tags: ["重要", "邮箱"]));
        await Service.CreateAsync(NewRecord("B", "密码B-12345678", category: "个人", tags: ["重要"]));

        var categories = await Service.ListCategoriesAsync();
        var tags = await Service.ListTagsAsync();

        Assert.Equal(["个人", "工作"], categories);
        Assert.Equal(["邮箱", "重要"], tags);
    }

    [Fact]
    public async Task 按分类与标签过滤()
    {
        await Service.CreateAsync(NewRecord("A", "密码A-12345678", category: "工作", tags: ["邮箱"]));
        await Service.CreateAsync(NewRecord("B", "密码B-12345678", category: "个人"));

        Assert.Single(await Service.ListAsync(category: "工作"));
        Assert.Single(await Service.ListAsync(tag: "邮箱"));
        Assert.Empty(await Service.ListAsync(category: "不存在"));
    }

    [Fact]
    public async Task 锁定后所有读写抛VaultLocked()
    {
        await Service.CreateAsync(NewRecord("锁定前", "密码-12345678"));
        Vault.Lock();

        await Assert.ThrowsAsync<VaultLockedException>(() => Service.ListAsync());
        await Assert.ThrowsAsync<VaultLockedException>(() => Service.CreateAsync(NewRecord("x", "y-12345678")));
        await Assert.ThrowsAsync<VaultLockedException>(() => Service.CountAsync());
    }

    [Fact]
    public async Task 解锁后索引重建仍能看到既有记录()
    {
        await Service.CreateAsync(NewRecord("持久记录", "密码-12345678"));
        Vault.Lock();
        await Vault.UnlockAsync(MasterPassword);

        Assert.Equal(1, await Service.CountAsync());
        Assert.Single(await Service.ListAsync(search: "持久"));
    }

    [Fact]
    public async Task 计数随增删变化()
    {
        Assert.Equal(0, await Service.CountAsync());
        var a = await Service.CreateAsync(NewRecord("A", "密码A-12345678"));
        await Service.CreateAsync(NewRecord("B", "密码B-12345678"));
        Assert.Equal(2, await Service.CountAsync());
        await Service.DeleteAsync(a.Id);
        Assert.Equal(1, await Service.CountAsync());
    }
}
