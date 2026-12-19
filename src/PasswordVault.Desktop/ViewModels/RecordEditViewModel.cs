using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PasswordVault.Core.Models;
using PasswordVault.Core.Security;

namespace PasswordVault.Desktop.ViewModels;

/// <summary>编辑窗口视图模型：新增或修改一条记录，含密码生成器（规格书 7.2）。</summary>
public partial class RecordEditViewModel : ObservableObject
{
    private readonly PasswordRecord? _existing;

    public RecordEditViewModel()
    {
        IsNew = true;
    }

    private RecordEditViewModel(PasswordRecord existing)
    {
        _existing = existing;
        IsNew = false;
        Title = existing.Title;
        UserName = existing.UserName;
        SetProperty(ref _password, existing.Password);
        Url = existing.Url;
        Notes = existing.Notes;
        Category = existing.Category;
        TagsText = string.Join("; ", existing.Tags);
        Favorite = existing.Favorite;
        foreach (var (key, value) in existing.CustomFields)
        {
            CustomFields.Add(new CustomFieldRow(key, value));
        }
    }

    public bool IsNew { get; }

    public string WindowTitle => IsNew ? LocaleManager.T("Str167") : LocaleManager.T("Str168");

    [ObservableProperty]
    private string _title = string.Empty;

    [ObservableProperty]
    private string _userName = string.Empty;

    [ObservableProperty]
    private string _password = string.Empty;

    [ObservableProperty]
    private string _url = string.Empty;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private string _category = string.Empty;

    [ObservableProperty]
    private string _tagsText = string.Empty;

    [ObservableProperty]
    private bool _favorite;

    [ObservableProperty]
    private string? _validationError;

    [ObservableProperty]
    private bool _passwordVisible = true;

    // 生成器选项（规格书 7.2）
    [ObservableProperty]
    private int _generateLength = PasswordGenerator.DefaultLength;

    [ObservableProperty]
    private bool _generateUpper = true;

    [ObservableProperty]
    private bool _generateLower = true;

    [ObservableProperty]
    private bool _generateDigits = true;

    [ObservableProperty]
    private bool _generateSymbols = true;

    [ObservableProperty]
    private bool _generateAvoidAmbiguous;

    public ObservableCollection<CustomFieldRow> CustomFields { get; } = [];

    [RelayCommand]
    private void GeneratePassword() =>
        Password = PasswordGenerator.Generate(
            length: GenerateLength,
            useLower: GenerateLower,
            useUpper: GenerateUpper,
            useDigits: GenerateDigits,
            useSymbols: GenerateSymbols,
            avoidAmbiguous: GenerateAvoidAmbiguous);

    [RelayCommand]
    private void AddCustomField() => CustomFields.Add(new CustomFieldRow(string.Empty, string.Empty));

    [RelayCommand]
    private void RemoveCustomField(CustomFieldRow? row)
    {
        if (row is not null)
        {
            CustomFields.Remove(row);
        }
    }

    public static RecordEditViewModel FromRecord(PasswordRecord record) => new(record);

    /// <summary>校验并生成待保存记录；失败返回 null 并填 ValidationError。</summary>
    public PasswordRecord? BuildRecord()
    {
        if (string.IsNullOrWhiteSpace(Title))
        {
            ValidationError = LocaleManager.T("Str169");
            return null;
        }

        if (Password.Length == 0)
        {
            ValidationError = LocaleManager.T("Str170");
            return null;
        }

        var record = _existing is null
            ? new PasswordRecord()
            : new PasswordRecord
            {
                Id = _existing.Id,
                CreatedAt = _existing.CreatedAt,
            };

        record.Title = Title.Trim();
        record.UserName = UserName.Trim();
        record.Password = Password;
        record.Url = Url.Trim();
        record.Notes = Notes;
        record.Category = Category.Trim();
        record.Tags = [.. TagsText
            .Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        record.Favorite = Favorite;
        record.CustomFields = CustomFields
            .Where(f => f.Key.Trim().Length > 0)
            .GroupBy(f => f.Key.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Last().Value);

        ValidationError = null;
        return record;
    }
}

/// <summary>自定义字段编辑行（规格书 7.2 自定义字段）。</summary>
public partial class CustomFieldRow : ObservableObject
{
    [ObservableProperty]
    private string _key;

    [ObservableProperty]
    private string _value;

    public CustomFieldRow(string key, string value)
    {
        _key = key;
        _value = value;
    }
}
