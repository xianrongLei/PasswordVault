using System.Windows;

namespace PasswordVault.Desktop;

/// <summary>修改主密码对话框：验证旧密码 → 重新封装 DEK（Core 5.5，不重加密记录）。</summary>
public partial class MasterPasswordChangeWindow : Window
{
    public MasterPasswordChangeWindow()
    {
        InitializeComponent();
        ThemeManager.StyleWindow(this);
        OldBox.Focus();
    }

    public string OldPasswordInput => OldBox.Password;
    public string NewPasswordInput => NewBox.Password;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (OldBox.Password.Length == 0 || NewBox.Password.Length == 0 || ConfirmBox.Password.Length == 0)
        {
            ChangeError.Text = LocaleManager.T("Str131");
            return;
        }

        if (NewBox.Password != ConfirmBox.Password)
        {
            ChangeError.Text = LocaleManager.T("Str132");
            return;
        }

        DialogResult = true;
    }
}
