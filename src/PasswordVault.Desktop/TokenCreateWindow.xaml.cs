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
            CreateError.Text = LocaleManager.T("Str155");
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
            CreateError.Text = LocaleManager.T("Str156");
            return;
        }

        var tokens = (Application.Current as App)?.TokenService;
        if (tokens is null)
        {
            CreateError.Text = LocaleManager.T("Str157");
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

            // 切到结果视图：明文放可复制的只读 TextBox（MessageBox 文字不可选，用户无法复制）
            FormPanel.Visibility = Visibility.Collapsed;
            ResultPanel.Visibility = Visibility.Visible;
            TokenBox.Text = plain;
            TokenBox.Focus();
            TokenBox.SelectAll();
            CreateButton.Visibility = Visibility.Collapsed;
            CancelButton.Visibility = Visibility.Collapsed;
            CopyButton.Visibility = Visibility.Visible;
            DoneButton.Visibility = Visibility.Visible;
            TryAutoCopy(plain);
        }
        catch (Exception ex)
        {
            CreateError.Text = LocaleManager.T("Str158") + ex.Message;
        }
    }

    private void TryAutoCopy(string plain)
    {
        try
        {
            Clipboard.SetText(plain);
        }
        catch (Exception)
        {
            // 剪贴板偶发被占用：有「复制」按钮兜底，不影响创建结果
        }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (PlainToken is not null)
        {
            TryAutoCopy(PlainToken);
        }
    }

    private void Done_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
    }
}
