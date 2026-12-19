using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PasswordVault.Core.Models;
using PasswordVault.Desktop.ViewModels;

namespace PasswordVault.Desktop;

/// <summary>
/// 快速搜索窗口（规格书 7.3）：置顶、自动聚焦、实时搜索、键盘导航，
/// 关闭/隐藏不终止后台服务。
/// </summary>
public partial class QuickSearchWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly Func<RecordMetadata, Task> _onOpen;

    public QuickSearchWindow(MainViewModel vm, Func<RecordMetadata, Task> onOpen)
    {
        _vm = vm;
        _onOpen = onOpen;
        InitializeComponent();
        ThemeManager.StyleWindow(this);
        ResultList.ItemsSource = _vm.Records;
    }

    public void ShowSearch()
    {
        Show();
        Activate();
        QueryBox.Focus();
        QueryBox.SelectAll();
        _ = _vm.RefreshAsync();
    }

    private void Query_Changed(object sender, TextChangedEventArgs e)
    {
        _vm.SearchText = QueryBox.Text;
        _ = _vm.RefreshAsync();
        if (ResultList.Items.Count > 0)
        {
            ResultList.SelectedIndex = 0;
        }
    }

    private void ResultList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            OpenSelected();
        }
    }

    private void Result_DoubleClick(object sender, MouseButtonEventArgs e) => OpenSelected();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Hide();
                break;
            case Key.Down:
                QueryBox.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                break;
            case Key.Enter:
                OpenSelected();
                break;
        }
    }

    private void OpenSelected()
    {
        if (ResultList.SelectedItem is RecordMetadata metadata)
        {
            Hide();
            _ = _onOpen(metadata);
        }
    }
}
