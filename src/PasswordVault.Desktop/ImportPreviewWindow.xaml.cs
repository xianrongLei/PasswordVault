using System.Windows;
using PasswordVault.Core.Interfaces;

namespace PasswordVault.Desktop;

/// <summary>导入预览确认（规格书 7.8：预览 → 用户确认 → 写入）。</summary>
public partial class ImportPreviewWindow : Window
{
    public ImportPreviewWindow(ImportPreview preview)
    {
        InitializeComponent();
        ThemeManager.StyleWindow(this);

        SummaryText.Text = $"格式: {preview.SourceFormat}    总行数: {preview.TotalRows}    " +
                           $"可导入: {preview.Records.Count}    问题: {preview.Issues.Count}";
        foreach (var issue in preview.Issues)
        {
            IssueList.Items.Add(issue.Line > 0 ? $"第 {issue.Line} 行: {issue.Message}" : issue.Message);
        }

        if (preview.Records.Count == 0)
        {
            OkButtonDisable();
        }
    }

    private void OkButtonDisable()
    {
        SummaryText.Text += "（没有可导入的记录）";
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
