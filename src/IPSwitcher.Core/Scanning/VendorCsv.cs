using System.Net;
using System.Text;

namespace IPSwitcher.Core.Scanning;

/// <summary>Reads the lists of the IEEE: "Registry,Assignment,Organization Name,Organization Address".</summary>
public static class VendorCsv
{
    private const int MaxNameLength = 120;

    /// <returns>Names by prefix; the prefixes have 6, 7 or 9 hexadecimal digits.</returns>
    /// <exception cref="InvalidDataException">The text is not such a list.</exception>
    public static IReadOnlyDictionary<string, string> Parse(string text)
    {
        var rows = ReadRows(text.TrimStart('﻿')).GetEnumerator();
        if (!rows.MoveNext() || rows.Current is not ["Registry", "Assignment", "Organization Name", ..])
        {
            throw new InvalidDataException("This is not a vendor list of the IEEE.");
        }

        var result = new Dictionary<string, string>();
        while (rows.MoveNext())
        {
            if (rows.Current is not [_, var assignment, var name, ..])
            {
                continue;
            }

            var prefix = assignment.Trim().ToUpperInvariant();
            name = Clean(name);
            if (prefix.Length is 6 or 7 or 9 && prefix.All(char.IsAsciiHexDigit) && name.Length > 0)
            {
                // A few old blocks are listed more than once.
                result.TryAdd(prefix, name);
            }
        }

        return result.Count > 0 ? result : throw new InvalidDataException("The vendor list is empty.");
    }

    private static string Clean(string name)
    {
        // Some names in the official lists are HTML encoded. Decoding comes first, because it can produce control characters.
        name = WebUtility.HtmlDecode(name);
        var text = string.Join(' ', string.Concat(name.Select(c => char.IsControl(c) ? ' ' : c)).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return text.Length > MaxNameLength ? text[..MaxNameLength] : text;
    }

    /// <summary>Quoted fields can contain commas, quotation marks and line breaks (RFC 4180).</summary>
    private static IEnumerable<List<string>> ReadRows(string text)
    {
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"')
                {
                    field.Append(c);
                }
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c is ',' or '\n')
            {
                row.Add(field.ToString());
                field.Clear();
                if (c == '\n')
                {
                    yield return row;
                    row = [];
                }
            }
            else if (c != '\r')
            {
                field.Append(c);
            }
        }

        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            yield return row;
        }
    }
}
