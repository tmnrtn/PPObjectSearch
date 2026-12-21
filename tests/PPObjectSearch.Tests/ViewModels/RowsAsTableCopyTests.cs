using PPObjectSearch.Core;
using PPObjectSearch.Models;
using PPObjectSearch.Services;

namespace PPObjectSearch.Tests.ViewModels;

/// <summary>Export ▾ › Copy › Rows as table: the rows shown, tab-separated with a header, on the clipboard.</summary>
[Collection(nameof(ClipboardText))]
public sealed class RowsAsTableCopyTests : IDisposable
{
    private readonly Action<string> _set = ClipboardText.Set;
    private readonly List<string> _copied = new();

    public RowsAsTableCopyTests() => ClipboardText.Set = _copied.Add;

    public void Dispose() => ClipboardText.Set = _set;

    [Fact]
    public void A_table_is_a_header_line_then_a_line_per_row_with_tabs_and_breaks_flattened()
    {
        var text = TableText.TabSeparated(["Name", "Note"], [["a\tb", "line one\r\nline two"], ["c", null]]);

        Assert.Equal(string.Join(Environment.NewLine, "Name\tNote", "a b\tline one line two", "c\t"), text);
    }

    [Fact]
    public void Copying_says_how_many_rows_went()
    {
        Assert.Equal("Copied 2 rows as a table.", TableText.Copy(["Name"], [["a"], ["b"]]));
        Assert.Equal("Nothing to copy - no rows are showing.", TableText.Copy(["Name"], []));
        Assert.Single(_copied);
    }

    [Fact]
    public async Task Recent_changes_copies_the_changes_shown()
    {
        var vm = ChangesViewModelTests.Window(ChangesViewModelTests.Timeline());
        await vm.LoadAsync();
        vm.SelectedType = "Web Resource";

        vm.CopyTableCommand.Execute(null);

        var lines = Assert.Single(_copied).Split(Environment.NewLine);
        Assert.Equal("When\tKind\tWhat\tType\tModified by\tResult\tState", lines[0]);
        Assert.Equal(2, lines.Length);
        Assert.Contains("\tnew_script.js\t", lines[1]);
        Assert.Equal("Copied 1 row as a table.", vm.Status);
        Assert.Single(vm.EntriesView.Cast<ChangeEntry>());
    }
}
