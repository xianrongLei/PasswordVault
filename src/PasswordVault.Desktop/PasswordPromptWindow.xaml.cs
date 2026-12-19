using System.Windows;
using PasswordVault.Core.Interfaces;

namespace PasswordVault.Desktop;

/// <summary>备份口令输入对话框（备份需确认两次；恢复可选恢复模式）。</summary>
public partial class PasswordPromptWindow : Window
{
    private readonly bool _requireConfirm;

    public PasswordPromptWindow(string prompt, bool requireConfirm, bool showModeSelector = false)
    {
        _requireConfirm = requireConfirm;
        InitializeComponent();
        ThemeManager.StyleWindow(this);
        PromptText.Text = prompt;
        Password2.Visibility = requireConfirm ? Visibility.Visible : Visibility.Collapsed;
        ModePanel.Visibility = showModeSelector ? Visibility.Visible : Visibility.Collapsed;
        Password1.Focus();
    }

    public string? Result { get; private set; }

    public RestoreMode SelectedMode => ReplaceMode.IsChecked == true ? RestoreMode.ReplaceAll : RestoreMode.MergeSkipExisting;

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var pwd = Password1.Password;
        if (pwd.Length == 0)
        {
            PromptError.Text = LocaleManager.T("Str131");
            return;
        }

        if (_requireConfirm && pwd != Password2.Password)
        {
            PromptError.Text = LocaleManager.T("Str132");
            return;
        }

        Result = pwd;
        DialogResult = true;
    }
}
