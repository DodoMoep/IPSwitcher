using System.Net;
using System.Text;

namespace IPSwitcher.Core.Scanning;

/// <summary>Writes a table as text. The cells can contain anything that a foreign device has sent.</summary>
public static class TableExport
{
    /// <summary>Spreadsheets treat a cell as a formula if it begins with one of these, also in their full-width form.</summary>
    private const string FormulaCharacters = "=+-@＝＋－＠";

    /// <param name="delimiter">Excel expects the list separator of the region.</param>
    public static string ToCsv(IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, string delimiter)
    {
        var text = new StringBuilder();
        foreach (var row in rows.Prepend(headers))
        {
            text.AppendJoin(delimiter, row.Select(ToCsvCell)).Append("\r\n");
        }

        return text.ToString();
    }

    /// <summary>A complete page without scripts, links or anything that is loaded from elsewhere.</summary>
    /// <param name="notes">Lines above the table.</param>
    public static string ToHtml(string title, IEnumerable<string> notes, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows, string language)
    {
        var text = new StringBuilder();
        text.Append("<!DOCTYPE html>\r\n<html lang=\"").Append(Encode(language)).Append("\">\r\n<head>\r\n<meta charset=\"utf-8\">\r\n")
            .Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">\r\n<title>")
            .Append(Encode(title))
            .Append("</title>\r\n<style>\r\nbody{font:14px 'Segoe UI',sans-serif;margin:24px;color:#1b1b1b;background:#fff}\r\n")
            .Append("table{border-collapse:collapse;margin-top:16px}\r\nth,td{text-align:left;vertical-align:top;padding:6px 12px;border-bottom:1px solid #ddd}\r\n")
            .Append("th{background:#f3f3f3}\r\np{margin:2px 0;color:#555}\r\n</style>\r\n</head>\r\n<body>\r\n<h1>")
            .Append(Encode(title)).Append("</h1>\r\n");
        foreach (var note in notes)
        {
            text.Append("<p>").Append(Encode(note)).Append("</p>\r\n");
        }

        text.Append("<table>\r\n<thead><tr>");
        foreach (var header in headers)
        {
            text.Append("<th>").Append(Encode(header)).Append("</th>");
        }

        text.Append("</tr></thead>\r\n<tbody>\r\n");
        foreach (var row in rows)
        {
            text.Append("<tr>");
            foreach (var cell in row)
            {
                text.Append("<td>").Append(Encode(cell)).Append("</td>");
            }

            text.Append("</tr>\r\n");
        }

        return text.Append("</tbody>\r\n</table>\r\n</body>\r\n</html>\r\n").ToString();
    }

    private static string ToCsvCell(string value)
    {
        var text = Clean(value);
        if (text.TrimStart() is [var first, ..] && FormulaCharacters.Contains(first))
        {
            // The apostrophe marks the cell as text.
            text = $"'{text}";
        }

        return $"\"{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    private static string Encode(string value) => WebUtility.HtmlEncode(Clean(value));

    /// <summary>Line breaks and other control characters would tear rows apart or confuse other programs.</summary>
    private static string Clean(string value) => string.Concat(value.ReplaceLineEndings(", ").Select(c => char.IsControl(c) ? ' ' : c));
}
