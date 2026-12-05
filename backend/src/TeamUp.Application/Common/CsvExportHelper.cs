// Date: 2026-11-24
// Purpose: RFC-4180 CSV builder with formula-injection neutralization (=, +, -, @, \t, \r) for exported rosters and applications.

using System.Buffers;
using System.Text;

namespace TeamUp.Application.Common;

public static class CsvExportHelper
{
    private static readonly SearchValues<char> NewLineChars = SearchValues.Create("\r\n");
    private static readonly SearchValues<char> FormulaPrefixChars = SearchValues.Create("=+-@\t");
    private static readonly SearchValues<char> QuotingChars = SearchValues.Create(",\"");

    public static string BuildCsv(IEnumerable<string> headers, IEnumerable<IEnumerable<string?>> rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine(FormatRow(headers));
        foreach (var row in rows)
        {
            sb.AppendLine(FormatRow(row));
        }
        return sb.ToString();
    }

    public static string FormatRow(IEnumerable<string?> cells) =>
        string.Join(",", cells.Select(EscapeCell));

    public static string EscapeCell(string? raw)
    {
        if (string.IsNullOrEmpty(raw))
            return string.Empty;

        var value = raw.AsSpan().ContainsAny(NewLineChars)
            ? raw.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ')
            : raw;

        // SEC-19: Neutralize spreadsheet formula execution even when preceded by whitespace or replaced CRLF.
        var trimmedStart = value.AsSpan().TrimStart(' ');
        if (trimmedStart.Length > 0 && FormulaPrefixChars.Contains(trimmedStart[0]))
            value = "'" + value;

        if (value.AsSpan().ContainsAny(QuotingChars))
            return $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

        return value;
    }
}
