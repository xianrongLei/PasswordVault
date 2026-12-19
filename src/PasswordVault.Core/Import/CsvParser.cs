using System.Text;

namespace PasswordVault.Core.Import;

/// <summary>
/// RFC 4180 CSV 解析（状态机实现，零第三方依赖）。
/// 支持引号字段内的逗号/换行/双写引号、CRLF/LF、UTF-8 BOM。
/// </summary>
public static class CsvParser
{
    public static List<string[]> Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        // 去掉 UTF-8 BOM
        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var i = 0;

        void EndField()
        {
            row.Add(field.ToString());
            field.Clear();
        }

        void EndRow()
        {
            EndField();
            rows.Add([.. row]);
            row.Clear();
        }

        while (i < text.Length)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    // 双写引号转义；单个引号结束引号段
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i += 2;
                        continue;
                    }

                    inQuotes = false;
                    i++;
                    continue;
                }

                field.Append(c);
                i++;
                continue;
            }

            switch (c)
            {
                case '"':
                    inQuotes = true;
                    i++;
                    break;
                case ',':
                    EndField();
                    i++;
                    break;
                case '\r':
                    EndRow();
                    i += (i + 1 < text.Length && text[i + 1] == '\n') ? 2 : 1;
                    break;
                case '\n':
                    EndRow();
                    i++;
                    break;
                default:
                    field.Append(c);
                    i++;
                    break;
            }
        }

        // 收尾：最后一个字段/行（文件不以换行结尾时）
        if (field.Length > 0 || row.Count > 0)
        {
            EndRow();
        }

        return rows;
    }
}
