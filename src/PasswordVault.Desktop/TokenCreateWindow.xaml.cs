using System.Windows;
using PasswordVault.Core.Interfaces;

namespace PasswordVault.Desktop;

/// <summary>Token 创建对话框（规格书 8.7）：名称 + 权限 + 有效期；明文结果只显示一次。</summary>
public partial class TokenCreateWindow : Window
{
    private static readonly int?[] ExpiryDays = [30, 90, 365, null];

    public TokenCreateWindow()
    {
        InitializeComponent();
        ThemeManager.StyleWindow(this);
        NameBox.Focus();
    }

    /// <summary>创建成功后的 Token 明文（仅本次可见）。</summary>
    public string? PlainToken { get; private set; }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            CreateError.Text = "Agent 名称不能为空";
            return;
        }

        var scopes = new List<string>();
        if (ScopeStatus.IsChecked == true)
        {
            scopes.Add(ApiScopes.Status);
        }

        if (ScopeSearch.IsChecked == true)
        {
            scopes.Add(ApiScopes.Search);
        }

        if (ScopeRead.IsChecked == true)
        {
            scopes.Add(ApiScopes.Read);
        }

        if (ScopeReveal.IsChecked == true)
        {
            scopes.Add(ApiScopes.Reveal);
        }

        if (ScopeWrite.IsChecked == true)
        {
            scopes.Add(ApiScopes.Write);
        }

        if (ScopeDelete.IsChecked == true)
        {
            scopes.Add(ApiScopes.Delete);
        }

        if (ScopeAdmin.IsChecked == true)
        {
            scopes.Add(ApiScopes.Admin);
        }

        if (scopes.Count == 0)
        {
            CreateError.Text = "至少选择一项权限";
            return;
        }

        var tokens = (Application.Current as App)?.TokenService;
        if (tokens is null)
        {
            CreateError.Text = "Token 服务不可用";
            return;
        }

        var days = ExpiryDays[Math.Clamp(ExpiryCombo.SelectedIndex, 0, ExpiryDays.Length - 1)];
        long? expiresAt = days is int d
            ? DateTimeOffset.UtcNow.ToUnixTimeSeconds() + (d * 86400L)
            : null;

        try
        {
            var (_, plain) = tokens.CreateAsync(name, scopes, expiresAt).GetAwaiter().GetResult();
            PlainToken = plain;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            CreateError.Text = "创建失败: " + ex.Message;
        }
    }
}
