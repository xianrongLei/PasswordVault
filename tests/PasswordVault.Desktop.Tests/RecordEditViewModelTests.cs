using PasswordVault.Desktop.ViewModels;
using Xunit;

namespace PasswordVault.Desktop.Tests;

/// <summary>编辑视图模型：校验、往返保真、标签与自定义字段、生成器联动。</summary>
public class RecordEditViewModelTests
{
    [Fact]
    public void 空标题_构建失败并给出校验信息()
    {
        var vm = new RecordEditViewModel();
        Assert.Null(vm.BuildRecord());
        Assert.Contains("名称", vm.ValidationError);
    }

    [Fact]
    public void 空密码_构建失败()
    {
        var vm = new RecordEditViewModel { Title = "site" };
        Assert.Null(vm.BuildRecord());
        Assert.Contains("密码", vm.ValidationError);
    }

    [Fact]
    public void 从记录加载_编辑保存后保留Id与创建时间()
    {
        var original = TestRecords.Make("id-1", "GitHub", "工作", pwd: "old-pass");
        original.CustomFields["备注"] = "keep me";

        var vm = RecordEditViewModel.FromRecord(original);
        Assert.False(vm.IsNew);
        Assert.Equal("GitHub", vm.Title);
        Assert.Equal("old-pass", vm.Password);
        Assert.Equal("keep me", vm.CustomFields.Single(f => f.Key == "备注").Value);

        vm.Title = "GitHub 企业版";
        var saved = vm.BuildRecord();
        Assert.NotNull(saved);
        Assert.Equal("id-1", saved!.Id);
        Assert.Equal(original.CreatedAt, saved.CreatedAt);
        Assert.Equal("GitHub 企业版", saved.Title);
        Assert.Equal("keep me", saved.CustomFields["备注"]);
    }

    [Fact]
    public void 标签文本_分号分隔解析()
    {
        var vm = new RecordEditViewModel { Title = "t", Password = "p", TagsText = " 前端 ; 工具;;dev " };
        var record = vm.BuildRecord();
        Assert.Equal(["前端", "工具", "dev"], record!.Tags);
    }

    [Fact]
    public void 自定义字段_同名键合并为一个_空键丢弃()
    {
        var vm = new RecordEditViewModel { Title = "t", Password = "p" };
        vm.AddCustomFieldCommand.Execute(null);
        vm.AddCustomFieldCommand.Execute(null);
        vm.AddCustomFieldCommand.Execute(null);
        vm.CustomFields[0].Key = "邮箱";
        vm.CustomFields[0].Value = "a@b.c";
        vm.CustomFields[1].Key = "邮箱";
        vm.CustomFields[1].Value = "d@e.f";
        var record = vm.BuildRecord();
        Assert.Single(record!.CustomFields);
        Assert.Equal("d@e.f", record.CustomFields["邮箱"]);
    }

    [Fact]
    public void 生成器_长度与字符类满足设置()
    {
        var vm = new RecordEditViewModel { GenerateLength = 20 };
        vm.GeneratePasswordCommand.Execute(null);
        Assert.Equal(20, vm.Password.Length);
        Assert.Contains(vm.Password, char.IsUpper);
        Assert.Contains(vm.Password, char.IsLower);
        Assert.Contains(vm.Password, char.IsDigit);
    }

    [Fact]
    public void 生成器_长度超上限时钳制为64()
    {
        var vm = new RecordEditViewModel { GenerateLength = 999 };
        vm.GeneratePasswordCommand.Execute(null);
        Assert.Equal(64, vm.Password.Length);
    }
}
