using PasswordVault.Core.Import;

namespace PasswordVault.Core.Tests;

/// <summary>RFC 4180 CSV 解析边界行为。</summary>
public sealed class CsvParserTests
{
    [Fact]
    public void 基本行列()
    {
        var rows = CsvParser.Parse("a,b,c\n1,2,3\n");

        Assert.Equal(2, rows.Count);
        Assert.Equal(["a", "b", "c"], rows[0]);
        Assert.Equal(["1", "2", "3"], rows[1]);
    }

    [Fact]
    public void 引号字段内的逗号与换行()
    {
        var rows = CsvParser.Parse("\"标题,带逗号\",\"两\n行\"\n");

        Assert.Single(rows);
        Assert.Equal("标题,带逗号", rows[0][0]);
        Assert.Equal("两\n行", rows[0][1]);
    }

    [Fact]
    public void 双写引号转义()
    {
        var rows = CsvParser.Parse("\"他说\"\"好\"\"\"\n");

        Assert.Equal("他说\"好\"", rows[0][0]);
    }

    [Fact]
    public void CRLF与LF混合换行()
    {
        var rows = CsvParser.Parse("a,b\r\nc,d\ne,f\r\n");

        Assert.Equal(3, rows.Count);
        Assert.Equal(["c", "d"], rows[1]);
        Assert.Equal(["e", "f"], rows[2]);
    }

    [Fact]
    public void UTF8_BOM被剥离()
    {
        var rows = CsvParser.Parse("\uFEFF标题,密码\nA,pw\n");

        Assert.Equal("标题", rows[0][0]);
    }

    [Fact]
    public void 末尾无换行的行也被解析()
    {
        var rows = CsvParser.Parse("a,b\n1,2");

        Assert.Equal(2, rows.Count);
        Assert.Equal(["1", "2"], rows[1]);
    }

    [Fact]
    public void 空字段与短行保持列对齐()
    {
        var rows = CsvParser.Parse("a,,c\n1,,\n");

        Assert.Equal(["a", "", "c"], rows[0]);
        Assert.Equal(["1", "", ""], rows[1]);
    }
}
