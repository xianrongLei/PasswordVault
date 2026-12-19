using PasswordVault.Core.Exceptions;
using PasswordVault.Infrastructure.Database.Entities;

namespace PasswordVault.Security.Tests;

/// <summary>CSV / JSON 导入：预览、确认、跳过与事务回滚（规格书 7.8）。</summary>
public sealed class ImportServiceTests : ServiceTestBase
{
    [Fact]
    public void CSV预览_中文表头_引号逗号_缺字段行进入问题清单()
    {
        var csv = """
            标题,用户名,密码,网址,标签,收藏
            "GitHub, Inc",octocat,"p@ss,1",https://github.com,代码;账号,是
            缺密码行,someone,,https://x.com,,
            ,noname,pw12345678,,,
            """;

        var preview = Import.PreviewCsv(csv);

        Assert.Equal("csv", preview.SourceFormat);
        Assert.Equal(3, preview.TotalRows);
        Assert.Single(preview.Records);
        Assert.Equal(2, preview.Issues.Count);

        var record = preview.Records[0];
        Assert.Equal("GitHub, Inc", record.Title);
        Assert.Equal("p@ss,1", record.Password);
        Assert.Equal(["代码", "账号"], record.Tags);
        Assert.True(record.Favorite);
    }

    [Fact]
    public void CSV预览_缺少必需列整体拒绝()
    {
        var preview = Import.PreviewCsv("标题,用户名\nA,someone\n");

        Assert.Empty(preview.Records);
        Assert.Single(preview.Issues);
    }

    [Fact]
    public void JSON预览_支持对象包裹与英文键()
    {
        var json = """
            {"items": [
              {"Title": "网银", "Password": "Bank-Pw-987654", "UserName": "张三", "Tags": ["银行", "重要"], "Favorite": true},
              {"title": "缺密"},
              "不是对象"
            ]}
            """;

        var preview = Import.PreviewJson(json);

        Assert.Equal(3, preview.TotalRows);
        Assert.Single(preview.Records);
        Assert.Equal(2, preview.Issues.Count);
        Assert.Equal("网银", preview.Records[0].Title);
        Assert.Equal("张三", preview.Records[0].UserName);
        Assert.Equal(["银行", "重要"], preview.Records[0].Tags);
        Assert.True(preview.Records[0].Favorite);
    }

    [Fact]
    public void JSON预览_非法JSON进入问题清单()
    {
        var preview = Import.PreviewJson("{ 这不是 JSON");

        Assert.Empty(preview.Records);
        Assert.Single(preview.Issues);
    }

    [Fact]
    public async Task 确认导入后记录可搜索到()
    {
        var preview = Import.PreviewCsv("标题,密码\n导入的A,pwA-12345678\n导入的B,pwB-12345678\n");

        var result = await Import.ImportAsync(preview);

        Assert.Equal(2, result.Imported);
        Assert.Equal(2, await Service.CountAsync());
        Assert.Single(await Service.ListAsync(search: "导入的A"));
    }

    [Fact]
    public async Task 导入跳过已存在Id的记录()
    {
        var existing = await Service.CreateAsync(NewRecord("已有", "密码A-12345678"));
        var preview = Import.PreviewJson(
            $$"""
            [{"id": "{{existing.Id}}", "title": "冲突", "password": "pwB-12345678"},
             {"title": "新增", "password": "pwC-12345678"}]
            """);

        var result = await Import.ImportAsync(preview);

        Assert.Equal(1, result.Imported);
        Assert.Equal(1, result.Skipped);
        var kept = await Service.GetAsync(existing.Id);
        Assert.Equal("已有", kept.Title);
    }

    [Fact]
    public async Task 锁定状态导入抛VaultLocked()
    {
        var preview = Import.PreviewCsv("标题,密码\nA,pw-12345678\n");
        Vault.Lock();

        await Assert.ThrowsAsync<VaultLockedException>(() => Import.ImportAsync(preview));
    }

    [Fact]
    public async Task 批量插入单事务_一条失败整批回滚()
    {
        var entity = new PasswordEntity
        {
            Id = "dup-id",
            EncryptedData = [1, 2, 3],
            Nonce = [4, 5, 6],
            AuthTag = [7, 8, 9],
            CreatedAt = 1,
            UpdatedAt = 1,
        };
        var duplicate = new PasswordEntity
        {
            Id = "dup-id",
            EncryptedData = [1],
            Nonce = [4],
            AuthTag = [7],
            CreatedAt = 1,
            UpdatedAt = 1,
        };

        await Assert.ThrowsAnyAsync<Exception>(() => Passwords.InsertManyAsync([entity, duplicate]));

        Assert.Equal(0, await Passwords.CountAsync());
    }

    [Fact]
    public async Task 导入后索引立即失效可见新记录()
    {
        Assert.Equal(0, await Service.CountAsync());
        // 先建立索引（空）
        Assert.Empty(await Service.ListAsync());

        await Import.ImportAsync(Import.PreviewCsv("标题,密码\n索引可见,pw-12345678\n"));

        Assert.Single(await Service.ListAsync());
    }
}
