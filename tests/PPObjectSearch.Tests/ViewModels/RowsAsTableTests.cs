using PPObjectSearch.Core;
using PPObjectSearch.Models;
using PPObjectSearch.Tests.Infrastructure;
using PPObjectSearch.ViewModels;

namespace PPObjectSearch.Tests.ViewModels;

/// <summary>Export ▾ › Copy › Rows as table on Search all environments and Compare objects: the rows showing, with a header.</summary>
[Collection(nameof(ClipboardText))]
public sealed class RowsAsTableTests : IDisposable
{
    private readonly Action<string> _set = ClipboardText.Set;
    private readonly List<string> _copied = new();

    public RowsAsTableTests() => ClipboardText.Set = _copied.Add;

    public void Dispose() => ClipboardText.Set = _set;

    private static EnvironmentSessionViewModel Contoso() => TestSessions.Connected(new FakeHttpHandler(),
        [TestSessions.Item("contact"), TestSessions.Item("account")],
        "https://contoso.crm11.dynamics.com", TestSessions.Solution("Contoso Core"));

    private static EnvironmentSessionViewModel Fabrikam() => TestSessions.Connected(new FakeHttpHandler(),
        [TestSessions.Item("account")],
        "https://fabrikam.crm4.dynamics.com", TestSessions.Solution("Fabrikam Sales"));

    [Fact]
    public void Search_all_environments_copies_the_rows_showing_with_where_each_came_from()
    {
        var search = new GlobalSearchViewModel([Contoso(), Fabrikam()]);

        search.CopyTableCommand.Execute(null);

        Assert.Equal("Copied 3 rows as a table.", search.Status);
        Assert.Equal(search.Status, search.StatusLine);
        var lines = _copied.Single().Split(Environment.NewLine);
        Assert.Equal("Environment\tEnvironment URL\tSolution\tName\tDisplay name\tObject type\tSub type\tState\tModified\tMaker portal link", lines[0]);
        Assert.StartsWith("contoso\thttps://contoso.crm11.dynamics.com\tContoso Core\taccount\t", lines[1]);
        Assert.StartsWith("fabrikam\t", lines[2]);
        Assert.Equal(4, lines.Length);
    }

    [Fact]
    public void Compare_copies_the_rows_showing_and_says_so_where_it_said_how_rows_were_paired()
    {
        var left = TestSessions.Connected(new FakeHttpHandler(), [TestSessions.Item("account"), TestSessions.Item("only_left")],
            "https://dev.crm11.dynamics.com", TestSessions.Solution("Core"));
        var right = TestSessions.Connected(new FakeHttpHandler(), [TestSessions.Item("account")],
            "https://prod.crm11.dynamics.com", TestSessions.Solution("Core"));
        using var compare = new CompareViewModel([left, right]);
        Assert.Equal(compare.MatchDescription, compare.StatusLine);

        compare.CopyTableCommand.Execute(null);

        Assert.Equal("Copied 2 rows as a table.", compare.Status);
        Assert.Equal(compare.Status, compare.StatusLine);
        var lines = _copied.Single().Split(Environment.NewLine);
        Assert.Equal("Status\tName\tObject type\tSub type\tLeft modified\tRight modified", lines[0]);
        Assert.Equal(3, lines.Length);

        compare.CompareCommand.Execute(null);
        Assert.Equal(compare.MatchDescription, compare.StatusLine);
    }

    [Fact]
    public void Nothing_showing_leaves_nothing_to_copy()
    {
        using var compare = new CompareViewModel([Contoso()]);

        Assert.False(compare.CopyTableCommand.CanExecute(null));
        Assert.False(compare.ExportCommand.CanExecute(null));
    }

    [Fact]
    public void The_table_text_keeps_each_value_in_its_cell()
    {
        var text = PPObjectSearch.Services.TableText.TabSeparated(["A", "B"], [["tab\there", "line\r\nbreak"]]);

        Assert.Equal($"A\tB{Environment.NewLine}tab here\tline break", text);
    }
}
