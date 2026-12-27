using PPObjectSearch.Core;

namespace PPObjectSearch.Services;

/// <summary>
/// Rows as tab-separated text with a header line - what Export ▾ › Copy › Rows as table puts on
/// the clipboard, so the rows paste into a spreadsheet as a table.
/// </summary>
public static class TableText
{
    /// <summary>The header line, then a line per row; tabs and line breaks inside a value become spaces.</summary>
    public static string TabSeparated(IEnumerable<string?> header, IEnumerable<IEnumerable<string?>> rows) =>
        string.Join(Environment.NewLine, rows.Select(Line).Prepend(Line(header)));

    /// <summary>Rows whose first is the header, as <see cref="TabSeparated(IEnumerable{string?}, IEnumerable{IEnumerable{string?}})"/> writes them.</summary>
    public static string Of(IEnumerable<IReadOnlyList<string?>> rows) =>
        string.Join(Environment.NewLine, rows.Select(Line));

    private static string Line(IEnumerable<string?> values) => string.Join('\t', values.Select(Cell));

    private static string Cell(string? value) =>
        (value ?? string.Empty).Replace('\t', ' ').Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ');

    /// <summary>
    /// Copies the rows as a table and says how that went, for the status bar: "Copied 12 rows as a
    /// table." or why the clipboard would not take them.
    /// </summary>
    public static string Copy(IReadOnlyList<string> header, IReadOnlyCollection<IEnumerable<string?>> rows)
    {
        if (rows.Count == 0) return "Nothing to copy - no rows are showing.";

        var noun = rows.Count == 1 ? "row" : "rows";
        return ClipboardText.TryCopy(TabSeparated(header, rows), out var failure)
            ? $"Copied {rows.Count:N0} {noun} as a table."
            : $"Could not copy - the clipboard is held by another application ({failure}).";
    }
}
