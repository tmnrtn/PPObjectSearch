namespace PPObjectSearch.Core;

/// <summary>
/// Rows of cells as tab-separated text, the header row first - so a copied table pastes into
/// Excel, a Teams or Confluence table, or a ticket as rows and columns.
/// </summary>
public static class TabSeparated
{
    public static string Of(IEnumerable<IReadOnlyList<string?>> rows) =>
        string.Join(Environment.NewLine, rows.Select(row => string.Join('\t', row.Select(Clean))));

    /// <summary>A tab or line break inside a cell would split it in two.</summary>
    private static string Clean(string? cell) =>
        string.IsNullOrEmpty(cell) ? string.Empty : cell.ReplaceLineEndings(" ").Replace('\t', ' ');
}
