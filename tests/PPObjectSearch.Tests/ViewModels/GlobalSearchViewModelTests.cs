using System.ComponentModel;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Tests.Infrastructure;
using PPObjectSearch.ViewModels;

namespace PPObjectSearch.Tests.ViewModels;

/// <summary>One keyword across every connected tab: the rows, the "In" pills with their counts, and the name groups.</summary>
public class GlobalSearchViewModelTests
{
    private const string FlowUrl = "https://make.powerapps.com/flow";

    private static EnvironmentSessionViewModel Contoso() => TestSessions.Connected(new FakeHttpHandler(),
        [
            TestSessions.Item("contact"),
            TestSessions.Item("Account sync", 29, "Process", makerUrl: FlowUrl),
            TestSessions.Item("account")
        ],
        "https://contoso.crm11.dynamics.com", TestSessions.Solution("Contoso Core"));

    private static EnvironmentSessionViewModel Fabrikam() => TestSessions.Connected(new FakeHttpHandler(),
        [TestSessions.Item("invoice"), TestSessions.Item("account")],
        "https://fabrikam.crm4.dynamics.com", TestSessions.Solution("Fabrikam Sales"));

    private static GlobalSearchViewModel Search(params EnvironmentSessionViewModel[] sessions) => new(sessions);

    private static GlobalSearchViewModel Search() =>
        Search(Contoso(), Fabrikam(), TestSessions.Disconnected("https://northwind.crm.dynamics.com"));

    private static string[] Shown(GlobalSearchViewModel search) =>
        search.RowsView.Cast<GlobalSearchRow>().Select(r => $"{r.Item.Name}@{r.Environment}").ToArray();

    /// <summary>
    /// Types into the box, then applies it the way a pill does - the box itself waits for a pause
    /// in typing, on a timer that only runs under a message loop.
    /// </summary>
    private static void Type(GlobalSearchViewModel search, string text)
    {
        search.SearchText = text;
        search.SelectScopeCommand.Execute(search.Scopes[1]);
        search.SelectScopeCommand.Execute(search.Scopes[0]);
    }

    [Fact]
    public void Every_connected_tab_is_listed_by_name_then_tab_order()
    {
        var search = Search();

        Assert.Equal(
            ["account@contoso", "account@fabrikam", "Account sync@contoso", "contact@contoso", "invoice@fabrikam"],
            Shown(search));
        Assert.Equal(2, search.EnvironmentCount);
        Assert.Equal("5 objects across 2 environment(s)", search.Summary);

        var first = search.RowsView.Cast<GlobalSearchRow>().First();
        Assert.Equal("Contoso Core", first.Solution);
        Assert.Equal(0, first.SessionOrder);
        Assert.Equal(EnvironmentSku.Unknown, first.EnvironmentSku);
    }

    [Fact]
    public void The_last_row_of_each_name_closes_its_group()
    {
        var search = Search();

        Assert.Equal([false, true, true, true, false], search.RowsView.Cast<GlobalSearchRow>().Select(r => r.IsGroupEnd));
    }

    [Fact]
    public void Sorting_by_another_column_drops_the_groups_and_sorting_by_name_brings_them_back()
    {
        var search = Search();

        search.RowsView.SortDescriptions.Add(new SortDescription(nameof(GlobalSearchRow.Environment), ListSortDirection.Ascending));
        Assert.All(search.RowsView.Cast<GlobalSearchRow>(), r => Assert.False(r.IsGroupEnd));

        search.RowsView.SortDescriptions.Clear();
        search.RowsView.SortDescriptions.Add(new SortDescription("Item.PrimaryLabel", ListSortDirection.Ascending));
        Assert.Contains(search.RowsView.Cast<GlobalSearchRow>(), r => r.IsGroupEnd);
    }

    [Fact]
    public void The_pills_are_all_then_one_per_tab_and_a_disconnected_tab_is_named_as_skipped()
    {
        var search = Search();

        Assert.Equal(["All", "contoso", "fabrikam", "northwind"], search.Scopes.Select(s => s.Label));
        Assert.Equal(["5", "3", "2", "—"], search.Scopes.Select(s => s.CountLabel));
        Assert.True(search.Scopes[0].IsAll);
        Assert.True(search.Scopes[0].IsSelected);
        Assert.Same(search.Scopes[0], search.SelectedScope);
        Assert.Equal(EnvironmentSku.Unknown, search.Scopes[0].EnvironmentSku);
        Assert.Equal(EnvironmentSku.Unknown, search.Scopes[1].EnvironmentSku);
        Assert.Equal("northwind is not connected and was skipped.", search.SkippedMessage);
    }

    [Fact]
    public void Several_disconnected_tabs_are_named_together()
    {
        var search = Search(TestSessions.Disconnected("https://a.crm.dynamics.com"), TestSessions.Disconnected("https://b.crm.dynamics.com"));

        Assert.Equal("a, b are not connected and were skipped.", search.SkippedMessage);
        Assert.Empty(search.Rows);
        Assert.Equal("0 objects across 0 environment(s)", search.Summary);
        Assert.False(search.ExportCommand.CanExecute(null));
    }

    [Fact]
    public void With_every_tab_connected_nothing_is_skipped()
    {
        Assert.Equal(string.Empty, Search(Contoso()).SkippedMessage);
    }

    [Fact]
    public void Typing_narrows_the_rows_and_recounts_every_pill()
    {
        var search = Search();

        Type(search, "ACCOUNT");

        Assert.Equal(["account@contoso", "account@fabrikam", "Account sync@contoso"], Shown(search));
        Assert.Equal("3 matches across 2 of 2 environment(s)", search.Summary);
        Assert.Equal([3, 2, 1, 0], search.Scopes.Select(s => s.Count));
        Assert.Equal([false, true, false], search.RowsView.Cast<GlobalSearchRow>().Select(r => r.IsGroupEnd));
    }

    [Fact]
    public void Typing_waits_for_a_pause_before_filtering()
    {
        var search = Search();

        search.SearchText = "invoice";
        search.SearchText = "invoice";

        Assert.Equal("invoice", search.SearchText);
        Assert.Equal(5, Shown(search).Length);
        Assert.Equal("5 objects across 2 environment(s)", search.Summary);
    }

    [Fact]
    public void Every_term_must_match_and_an_environment_name_counts_as_a_match()
    {
        var search = Search();

        Type(search, "account fabrikam");

        Assert.Equal(["account@fabrikam"], Shown(search));
        Assert.Equal("1 matches across 1 of 2 environment(s)", search.Summary);
    }

    [Fact]
    public void A_pill_narrows_to_its_tab_and_a_disconnected_one_cannot_be_picked()
    {
        var search = Search();
        var fabrikam = search.Scopes[2];

        search.SelectScopeCommand.Execute(fabrikam);

        Assert.Same(fabrikam, search.SelectedScope);
        Assert.Equal([false, false, true, false], search.Scopes.Select(s => s.IsSelected));
        Assert.Equal(["account@fabrikam", "invoice@fabrikam"], Shown(search));
        Assert.Equal("2 matches across 1 of 2 environment(s)", search.Summary);

        search.SelectScopeCommand.Execute(search.Scopes[3]);
        search.SelectScopeCommand.Execute("not a scope");

        Assert.Same(fabrikam, search.SelectedScope);
    }

    [Fact]
    public void Nothing_found_leaves_nothing_to_export()
    {
        var search = Search();
        Assert.True(search.ExportCommand.CanExecute(null));

        Type(search, "nowhere");

        Assert.Empty(Shown(search));
        Assert.False(search.ExportCommand.CanExecute(null));
    }

    [Fact]
    public void Only_a_row_with_a_maker_link_can_be_opened()
    {
        var search = Search();
        var rows = search.RowsView.Cast<GlobalSearchRow>().ToList();

        Assert.True(search.OpenLinkCommand.CanExecute(rows.Single(r => r.Item.Name == "Account sync")));
        Assert.False(search.OpenLinkCommand.CanExecute(rows[0]));
        Assert.False(search.OpenLinkCommand.CanExecute(null));
    }

    [Fact]
    public void A_pill_count_says_when_it_changes()
    {
        var scope = new SearchScope { Label = "contoso" };
        var changed = new List<string?>();
        scope.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        scope.Count = 1200;
        scope.Count = 1200;

        Assert.Equal([nameof(SearchScope.Count), nameof(SearchScope.CountLabel)], changed);
        Assert.Equal(1200.ToString("N0"), scope.CountLabel);
    }

    [Fact]
    public void Refresh_reads_the_tabs_again_so_one_connected_since_is_searched()
    {
        var tabs = new List<EnvironmentSessionViewModel> { Contoso(), TestSessions.Disconnected("https://northwind.crm.dynamics.com") };
        var search = new GlobalSearchViewModel(tabs);
        Assert.Equal("3 objects across 1 environment(s)", search.Summary);

        tabs.Add(Fabrikam());
        search.RefreshCommand.Execute(null);

        Assert.Equal(["All", "contoso", "northwind", "fabrikam"], search.Scopes.Select(s => s.Label));
        Assert.Equal("5 objects across 2 environment(s)", search.Summary);
        Assert.Equal(5, search.Rows.Count);
        Assert.Equal("northwind is not connected and was skipped.", search.StatusLine);
    }

    [Fact]
    public void Refresh_keeps_the_search_and_the_environment_picked()
    {
        var tabs = new List<EnvironmentSessionViewModel> { Contoso(), Fabrikam() };
        var search = new GlobalSearchViewModel(tabs);
        search.SelectScopeCommand.Execute(search.Scopes[2]);
        Type(search, "account");
        search.SelectScopeCommand.Execute(search.Scopes[2]);

        search.RefreshCommand.Execute(null);

        Assert.Equal("fabrikam", search.SelectedScope.Label);
        Assert.Equal([false, false, true], search.Scopes.Select(s => s.IsSelected));
        Assert.Equal(["account@fabrikam"], Shown(search));
    }

    [Fact]
    public void Refresh_goes_back_to_all_when_the_tab_picked_has_closed()
    {
        var fabrikam = Fabrikam();
        var tabs = new List<EnvironmentSessionViewModel> { Contoso(), fabrikam };
        var search = new GlobalSearchViewModel(tabs);
        search.SelectScopeCommand.Execute(search.Scopes[2]);

        tabs.Remove(fabrikam);
        search.RefreshCommand.Execute(null);

        Assert.True(search.SelectedScope.IsAll);
        Assert.True(search.Scopes[0].IsSelected);
        Assert.Equal("3 objects across 1 environment(s)", search.Summary);
    }

    [Fact]
    public void A_row_opens_from_the_selection_and_a_closed_tab_says_to_refresh()
    {
        var contoso = Contoso();
        var tabs = new List<EnvironmentSessionViewModel> { contoso, Fabrikam() };
        var search = new GlobalSearchViewModel(tabs);
        Assert.False(search.OpenCommand.CanExecute(null));

        search.SelectedRow = search.RowsView.Cast<GlobalSearchRow>().First(r => r.Source == contoso);
        Assert.True(search.OpenCommand.CanExecute(null));
        Assert.True(search.OpenLinkCommand.CanExecute(search.RowsView.Cast<GlobalSearchRow>().Single(r => r.Item.Name == "Account sync")));

        tabs.Remove(contoso);
        search.OpenCommand.Execute(null);

        Assert.Equal("contoso is no longer connected - Refresh (F5) to search the tabs as they are now.", search.Status);
        Assert.Equal(search.Status, search.StatusLine);
    }

    [Fact]
    public void Nothing_found_leaves_nothing_to_copy()
    {
        var search = Search();
        Assert.True(search.CopyTableCommand.CanExecute(null));

        Type(search, "nowhere");

        Assert.False(search.CopyTableCommand.CanExecute(null));
    }
}
