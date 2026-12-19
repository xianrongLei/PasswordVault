using System.Windows;
using PasswordVault.Desktop.ViewModels;

namespace PasswordVault.Desktop;

/// <summary>新增/编辑记录窗口（规格书 7.2 编辑窗口）。</summary>
public partial class RecordEditWindow : Window
{
    public RecordEditWindow(RecordEditViewModel viewModel)
    {
        ViewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        ThemeManager.StyleWindow(this);
    }

    public RecordEditViewModel ViewModel { get; }

    public PasswordVault.Core.Models.PasswordRecord? Result { get; private set; }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        Result = ViewModel.BuildRecord();
        if (Result is null)
        {
            return;
        }

        DialogResult = true;
    }
}
