using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace PasswordVault.Desktop;

/// <summary>
/// GridView 列宽自适应：按权重比例（如 "45,30,25"）分配列宽，窗口缩放/拖动分隔条时自动重填。
/// 背景：WPF 的 GridViewColumn 没有 * 宽度，固定宽度留白、末列 NaN 又只按内容撑开，
/// 表格无法默认铺满列表区域，用附加属性统一按比例分配。
/// </summary>
public static class ListViewColumnAutoWidth
{
    public static readonly DependencyProperty WeightsProperty =
        DependencyProperty.RegisterAttached(
            "Weights", typeof(string), typeof(ListViewColumnAutoWidth),
            new PropertyMetadata(null, OnWeightsChanged));

    public static string GetWeights(DependencyObject element) =>
        (string)element.GetValue(WeightsProperty);

    public static void SetWeights(DependencyObject element, string value) =>
        element.SetValue(WeightsProperty, value);

    private static void OnWeightsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not ListView listView)
        {
            return;
        }

        listView.Loaded += (_, _) => Apply(listView);
        listView.SizeChanged += (_, _) => Apply(listView);
    }

    private static void Apply(ListView listView)
    {
        if (listView.View is not GridView gridView || gridView.Columns.Count == 0)
        {
            return;
        }

        var weights = GetWeights(listView)?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => double.TryParse(s, CultureInfo.InvariantCulture, out var w) && w > 0 ? w : double.NaN)
            .Where(w => !double.IsNaN(w))
            .ToList();
        if (weights is not { Count: > 0 })
        {
            return;
        }

        var count = Math.Min(weights.Count, gridView.Columns.Count);
        var total = weights.Take(count).Sum();

        // 扣掉滚动条与内边距余量，避免刚好溢出反而出现横向滚动条
        var available = Math.Max(120,
            listView.ActualWidth - SystemParameters.VerticalScrollBarWidth - 24);
        for (var i = 0; i < count; i++)
        {
            gridView.Columns[i].Width = Math.Max(60, available * weights[i] / total);
        }
    }
}
