using System.Globalization;
using System.IO;
using System.Text;
using PPObjectSearch.Models;

namespace PPObjectSearch.Services;

public static class CsvExporter
{
    private static readonly string[] Headers =
    {
        "Name", "Display name", "Schema name", "Object type", "Sub type", "Related table",
        "State", "Customizable", "Owner", "Created", "Modified", "Object id", "Maker portal link"
    };

    public static void Write(string path, IEnumerable<SolutionComponentItem> items) =>
        Write(path, items.Select(i => (i, (IReadOnlyList<string?>)Array.Empty<string?>())), Array.Empty<string>());

    /// <summary>
    /// Writes items with columns of their own ahead of the item's - the environment and solution
    /// each row came from, when rows from several are exported together.
    /// </summary>
    public static void Write(
        string path,
        IEnumerable<(SolutionComponentItem Item, IReadOnlyList<string?> Leading)> rows,
        IReadOnlyList<string> leadingHeaders)
    {
        var builder = new StringBuilder();
        builder.AppendLine(Line(leadingHeaders.Concat(Headers)));

        foreach (var (item, leading) in rows)
        {
            builder.AppendLine(string.Join(",", leading.Concat(new[]
            {
                item.Name,
                item.DisplayName,
                item.SchemaName,
                item.ComponentTypeName,
                item.SubType,
                item.PrimaryEntityName,
                item.ManagedLabel,
                item.IsCustomizable ? "Yes" : "No",
                item.Owner,
                Format(item.CreatedOn),
                Format(item.ModifiedOn),
                item.ObjectId == Guid.Empty ? null : item.ObjectId.ToString(),
                item.MakerUrl
            }).Select(Escape)));
        }

        // UTF-8 with BOM so Excel opens non-ASCII names correctly.
        File.WriteAllText(path, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static string Format(DateTimeOffset? value) =>
        value?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? string.Empty;

    /// <summary>
    /// Writes lines already made with <see cref="Line"/>, as UTF-8 with a BOM so Excel opens
    /// non-ASCII names correctly.
    /// </summary>
    public static void WriteLines(string path, IEnumerable<string> lines) =>
        File.WriteAllLines(path, lines, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));

    /// <summary>One CSV line, every field escaped by <see cref="Escape"/>.</summary>
    public static string Line(IEnumerable<string?> values) => string.Join(",", values.Select(Escape));

    public static string Line(params string?[] values) => Line((IEnumerable<string?>)values);

    /// <summary>
    /// One field. Every export goes through here so they cannot drift apart again.
    ///
    /// Component names, row values and error text are written by other people, and a spreadsheet
    /// reads a field that starts with = + - @ (or a tab or carriage return) as a formula - so
    /// =HYPERLINK(...) in a display name would run when the file is opened. Such a field is
    /// prefixed with a quote - leading spaces do not hide it. Fields holding a comma, quote or line
    /// break are quoted, so a multi-line value stays in its own cell.
    /// </summary>
    public static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        var first = value.TrimStart(' ');
        if (first.Length > 0 && first[0] is '=' or '+' or '-' or '@' or '\t' or '\r') value = "'" + value;

        return value.IndexOfAny(QuoteTriggers) >= 0
            ? '"' + value.Replace("\"", "\"\"") + '"'
            : value;
    }

    private static readonly char[] QuoteTriggers = { ',', '"', '\n', '\r' };

    /// <summary>
    /// The same rows as a table to paste: tab-separated, one row a line, so a spreadsheet or a
    /// Teams or email table takes them cell by cell. Built from the CSV lines an export writes, so
    /// Copy and Save always hold the same columns. Tabs and line breaks inside a value become spaces.
    /// </summary>
    public static string ToTable(IEnumerable<string> csvLines) =>
        TableText.Of(csvLines.Select(line => (IReadOnlyList<string?>)Fields(line)));

    /// <summary>The fields of one CSV line as <see cref="Line(IEnumerable{string?})"/> wrote them, quotes undone.</summary>
    internal static List<string> Fields(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var quoted = false;

        var i = 0;
        while (i < line.Length)
        {
            var c = line[i];
            // A doubled quote inside quotes is one quote, and takes both characters.
            var escapedQuote = quoted && c == '"' && i + 1 < line.Length && line[i + 1] == '"';
            if (escapedQuote) field.Append('"');
            else if (c == '"') quoted = !quoted;
            else if (c == ',' && !quoted) { fields.Add(field.ToString()); field.Clear(); }
            else field.Append(c);

            i += escapedQuote ? 2 : 1;
        }

        fields.Add(field.ToString());
        return fields;
    }
}
