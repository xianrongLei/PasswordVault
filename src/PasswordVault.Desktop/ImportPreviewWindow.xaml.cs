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

        SummaryText.Text = string.Format(LocaleManager.T("Str102"), preview.SourceFormat, preview.TotalRows) + "    " +
                           string.Format(LocaleManager.T("Str103"), preview.Records.Count, preview.Issues.Count);
        foreach (var issue in preview.Issues)
        {
            IssueList.Items.Add(issue.Line > 0 ? string.Format(LocaleManager.T("Str104"), issue.Line, issue.Message) : issue.Message);
        }

        if (preview.Records.Count == 0)
        {
            OkButtonDisable();
        }
    }

    private void OkButtonDisable()
    {
        SummaryText.Text += LocaleManager.T("Str105");
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
