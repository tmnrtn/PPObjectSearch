using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using System.Windows.Threading;
using PPObjectSearch.Core;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Models;
using PPObjectSearch.Services;

namespace PPObjectSearch.ViewModels;

/// <summary>One result, tagged with the environment it came from.</summary>
public sealed class GlobalSearchRow : ObservableObject
{
    public required EnvironmentSessionViewModel Source { get; init; }
    public required string Environment { get; init; }
    public required string Solution { get; init; }
    public required SolutionComponentItem Item { get; init; }

    /// <summary>The tab's position, so a name group lists its environments in sidebar order.</summary>
    public int SessionOrder { get; init; }

    public EnvironmentSku EnvironmentSku => Source.EnvironmentSku;

    /// <summary>Whether the current search terms match, worked out once per search rather than
    /// once per filter pass and once more per scope count.</summary>
    internal bool IsMatch { get; set; } = true;

    private bool _isGroupEnd;
    /// <summary>The last row of a run with the same name, while the list is sorted by name - the
    /// grid draws a stronger line under it so each object's environments read as one group.</summary>
    public bool IsGroupEnd
    {
        get => _isGroupEnd;
        set => SetProperty(ref _isGroupEnd, value);
    }
}

/// <summary>One "In" pill: every environment, or a single one.</summary>
public sealed class SearchScope : ObservableObject
{
    public EnvironmentSessionViewModel? Session { get; init; }
    public required string Label { get; init; }
    public bool IsAll => Session is null;
    public bool IsConnected { get; init; } = true;
    public EnvironmentSku EnvironmentSku => Session?.EnvironmentSku ?? EnvironmentSku.Unknown;

    private int _count;
    public int Count
    {
        get => _count;
        set
        {
            if (SetProperty(ref _count, value)) OnPropertyChanged(nameof(CountLabel));
        }
    }

    /// <summary>A disconnected environment has nothing to count.</summary>
    public string CountLabel => IsConnected ? Count.ToString("N0") : "—";

    private bool _isSelected;
    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }
}

/// <summary>
/// One keyword across every connected tab at once - "which environments have this thing?".
/// Runs entirely against the already-loaded lists, so it costs no requests.
/// </summary>
public sealed class GlobalSearchViewModel : ObservableObject
{
    /// <summary>The columns an export puts ahead of each item's own.</summary>
    private static readonly string[] ExportLeadingHeaders = ["Environment", "Environment URL", "Solution"];

    private static readonly string[] TableHeaders =
        ["Environment", "Environment URL", "Solution", "Name", "Display name", "Object type", "Sub type", "State", "Modified", "Maker portal link"];

    private readonly List<GlobalSearchRow> _all = new();
    private readonly IEnumerable<EnvironmentSessionViewModel> _sessions;
    private readonly DispatcherTimer _debounce;
    private string[] _terms = Array.Empty<string>();

    /// <param name="sessions">The open tabs - the shell's own list, so Refresh finds tabs opened or connected since.</param>
    public GlobalSearchViewModel(IEnumerable<EnvironmentSessionViewModel> sessions)
    {
        _sessions = sessions;
        _selectedScope = new SearchScope { Label = "All", IsSelected = true };

        RowsView = (ListCollectionView)CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = Filter;

        // Name first, so one object's copies in each environment sit together. A typed comparer
        // rather than SortDescriptions, which look the property path up by reflection on every
        // comparison - across every connected tab's objects, on every keystroke. Sorting by a
        // column header replaces it with that column's sort as usual.
        RowsView.CustomSort = ByName.Instance;
        ((System.Collections.Specialized.INotifyCollectionChanged)RowsView.SortDescriptions).CollectionChanged += (_, _) => MarkGroupEnds();

        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            Apply();
        };

        OpenLinkCommand = new RelayCommand(
            // Each row opens in its own environment's browser profile.
            p => Row(p)?.Source.OpenUrl(Row(p)?.Item.MakerUrl),
            p => Row(p)?.Item.MakerUrl is not null);

        OpenCommand = new RelayCommand(p => Open(Row(p)), p => Row(p) is not null);
        ExportCommand = new RelayCommand(_ => Export(), _ => RowsView.Count > 0);
        CopyTableCommand = new RelayCommand(_ => CopyTable(), _ => RowsView.Count > 0);
        RefreshCommand = new RelayCommand(_ => Read());

        SelectScopeCommand = new RelayCommand(p =>
        {
            if (p is SearchScope { IsConnected: true } scope) SelectedScope = scope;
        });

        Read();
    }

    public ObservableCollection<GlobalSearchRow> Rows { get; } = new();
    public ListCollectionView RowsView { get; }

    /// <summary>"All" followed by one entry per tab, connected or not.</summary>
    public ObservableCollection<SearchScope> Scopes { get; } = new();

    /// <summary>The row in the maker portal, in its environment's browser profile.</summary>
    public RelayCommand OpenLinkCommand { get; }

    /// <summary>The row's details, from its own tab - what Enter and a double-click do.</summary>
    public RelayCommand OpenCommand { get; }

    /// <summary>Export ▾ › Save › CSV…</summary>
    public RelayCommand ExportCommand { get; }

    /// <summary>Export ▾ › Copy › Rows as table.</summary>
    public RelayCommand CopyTableCommand { get; }

    /// <summary>Reads the open tabs again (F5), so a tab connected since is searched too.</summary>
    public RelayCommand RefreshCommand { get; }

    public RelayCommand SelectScopeCommand { get; }

    private GlobalSearchRow? _selectedRow;
    /// <summary>The row the grid has selected - what Enter and the row menu act on.</summary>
    public GlobalSearchRow? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (!SetProperty(ref _selectedRow, value)) return;
            OpenCommand.RaiseCanExecuteChanged();
            OpenLinkCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>The row a command was given, else the one selected.</summary>
    private GlobalSearchRow? Row(object? parameter) => parameter as GlobalSearchRow ?? SelectedRow;

    public int EnvironmentCount => _all.Select(r => r.Source).Distinct().Count();

    private string _skippedMessage = string.Empty;
    /// <summary>Which tabs were left out because they are not connected.</summary>
    public string SkippedMessage
    {
        get => _skippedMessage;
        private set
        {
            if (SetProperty(ref _skippedMessage, value)) OnPropertyChanged(nameof(StatusLine));
        }
    }

    private string _status = string.Empty;
    /// <summary>What the last export, copy or open did, or why it could not.</summary>
    public string Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(StatusLine));
        }
    }

    /// <summary>The status bar's left side: what just happened, else which tabs were skipped.</summary>
    public string StatusLine => string.IsNullOrEmpty(Status) ? SkippedMessage : Status;

    private string _searchText = string.Empty;
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (!SetProperty(ref _searchText, value)) return;
            _debounce.Stop();
            _debounce.Start();
        }
    }

    private SearchScope _selectedScope;
    /// <summary>Narrows the results to one environment; the text match on environment names still works too.</summary>
    public SearchScope SelectedScope
    {
        get => _selectedScope;
        set
        {
            if (!SetProperty(ref _selectedScope, value)) return;
            foreach (var scope in Scopes) scope.IsSelected = ReferenceEquals(scope, value);
            Apply();
        }
    }

    private string _summary = string.Empty;
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    /// <summary>
    /// Takes the open tabs' loaded lists - again on Refresh, when a tab connected since shows up -
    /// keeping the search and, while its tab is still connected, the environment picked.
    /// </summary>
    private void Read()
    {
        var sessionList = _sessions.ToList();
        var picked = _selectedScope.Session;

        _all.Clear();
        Scopes.Clear();
        Scopes.Add(new SearchScope { Label = "All" });

        foreach (var (session, order) in sessionList.Select((s, i) => (s, i)))
        {
            Scopes.Add(new SearchScope { Session = session, Label = session.Title, IsConnected = session.IsConnected });
            if (session.IsConnected) _all.AddRange(RowsOf(session, order));
        }

        var skipped = sessionList.Where(s => !s.IsConnected).Select(s => s.Title).ToList();
        SkippedMessage = skipped.Count switch
        {
            0 => string.Empty,
            1 => $"{skipped[0]} is not connected and was skipped.",
            _ => $"{string.Join(", ", skipped)} are not connected and were skipped."
        };
        Status = string.Empty;

        Rows.Clear();
        foreach (var row in _all) Rows.Add(row);

        _selectedScope = Scopes.FirstOrDefault(s => s is { IsConnected: true, Session: not null } && ReferenceEquals(s.Session, picked)) ?? Scopes[0];
        foreach (var scope in Scopes) scope.IsSelected = ReferenceEquals(scope, _selectedScope);
        OnPropertyChanged(nameof(SelectedScope));
        OnPropertyChanged(nameof(EnvironmentCount));
        Apply();
    }

    private static IEnumerable<GlobalSearchRow> RowsOf(EnvironmentSessionViewModel session, int order) =>
        session.AllItems.Select(item => new GlobalSearchRow
        {
            Source = session,
            Environment = session.Title,
            Solution = session.SelectedSolution?.FriendlyName ?? string.Empty,
            Item = item,
            SessionOrder = order
        });

    private void Apply()
    {
        _terms = SearchText
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.ToLowerInvariant())
            .ToArray();

        // The pill counts ignore the scope itself, so each one says what picking it would show.
        // One pass decides every row and counts every scope at once.
        var perSession = new Dictionary<EnvironmentSessionViewModel, int>();
        var matching = 0;

        foreach (var row in _all)
        {
            row.IsMatch = MatchesTerms(row);
            if (!row.IsMatch) continue;

            matching++;
            perSession[row.Source] = perSession.GetValueOrDefault(row.Source) + 1;
        }

        Scopes[0].Count = matching;
        foreach (var scope in Scopes.Where(s => !s.IsAll))
        {
            scope.Count = scope.Session is null ? 0 : perSession.GetValueOrDefault(scope.Session);
        }

        RowsView.Refresh();
        MarkGroupEnds();

        var shown = RowsView.Count;
        var environments = RowsView.Cast<GlobalSearchRow>().Select(r => r.Source).Distinct().Count();

        Summary = string.IsNullOrWhiteSpace(SearchText) && SelectedScope.IsAll
            ? $"{shown:N0} objects across {EnvironmentCount} environment(s)"
            : $"{shown:N0} matches across {environments} of {EnvironmentCount} environment(s)";

        ExportCommand.RaiseCanExecuteChanged();
        CopyTableCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(IsListEmpty));
        OnPropertyChanged(nameof(CanClearFilters));
        OnPropertyChanged(nameof(EmptyHeading));
        OnPropertyChanged(nameof(EmptyText));
    }

    /// <summary>Nothing listed: why is said in the grid's place.</summary>
    public bool IsListEmpty => RowsView.IsEmpty;

    public bool CanClearFilters => _all.Count > 0;

    public string EmptyHeading => _all.Count == 0 ? "Nothing to search" : "Nothing matches";

    public string EmptyText => (_all.Count > 0, SelectedScope.IsAll) switch
    {
        (true, true) => $"No object in any environment matches '{SearchText.Trim()}'.",
        (true, false) => $"No object in {SelectedScope.Label} matches '{SearchText.Trim()}'.",
        _ when SkippedMessage.Length > 0 => "No tab is connected. Connect one, then Refresh (F5) to search its objects.",
        _ => "The connected tabs list no objects."
    };

    private RelayCommand? _clearFiltersCommand;
    public RelayCommand ClearFiltersCommand => _clearFiltersCommand ??= new RelayCommand(_ =>
    {
        _debounce.Stop();
        _searchText = string.Empty;
        OnPropertyChanged(nameof(SearchText));
        if (!ReferenceEquals(SelectedScope, Scopes[0])) SelectedScope = Scopes[0];
        else Apply();
    });

    /// <summary>Only meaningful while the list is sorted by name; any other order clears it.</summary>
    private void MarkGroupEnds()
    {
        var byName = RowsView.CustomSort is ByName ||
                     (RowsView.SortDescriptions.Count > 0 &&
                      RowsView.SortDescriptions[0].PropertyName == "Item.PrimaryLabel");

        GlobalSearchRow? previous = null;
        foreach (GlobalSearchRow row in RowsView)
        {
            if (previous is not null)
            {
                previous.IsGroupEnd = byName && !string.Equals(
                    previous.Item.PrimaryLabel, row.Item.PrimaryLabel, StringComparison.CurrentCultureIgnoreCase);
            }

            previous = row;
        }

        if (previous is not null) previous.IsGroupEnd = false;
    }

    private bool Filter(object obj) =>
        obj is GlobalSearchRow row &&
        (SelectedScope.IsAll || ReferenceEquals(row.Source, SelectedScope.Session)) &&
        row.IsMatch;

    /// <summary>Name, then the tab's place in the sidebar.</summary>
    private sealed class ByName : System.Collections.IComparer
    {
        public static readonly ByName Instance = new();

        public int Compare(object? x, object? y)
        {
            if (x is not GlobalSearchRow a || y is not GlobalSearchRow b) return 0;

            var byName = string.Compare(a.Item.PrimaryLabel, b.Item.PrimaryLabel, StringComparison.CurrentCultureIgnoreCase);
            return byName != 0 ? byName : a.SessionOrder.CompareTo(b.SessionOrder);
        }
    }

    private bool MatchesTerms(GlobalSearchRow row) =>
        Array.TrueForAll(_terms, term =>
            row.Item.SearchIndex.Contains(term, StringComparison.Ordinal) ||
            row.Environment.Contains(term, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The row's details from the tab it came from. A tab closed or signed out since the search
    /// read it cannot read them, so the status bar says to read the tabs again.
    /// </summary>
    private void Open(GlobalSearchRow? row)
    {
        if (row is null) return;

        if (!row.Source.IsConnected || !_sessions.Contains(row.Source))
        {
            Status = $"{row.Environment} is no longer connected - Refresh (F5) to search the tabs as they are now.";
            return;
        }

        row.Source.OpenDetails(row.Item);
    }

    private void CopyTable()
    {
        var rows = RowsView.Cast<GlobalSearchRow>()
            .Select(r => (IEnumerable<string?>)
            [
                r.Environment, r.Source.EnvironmentUrl, r.Solution, r.Item.Name, r.Item.DisplayName, r.Item.ComponentTypeName,
                r.Item.SubType, r.Item.ManagedLabel,
                r.Item.ModifiedOn?.ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture),
                r.Item.MakerUrl
            ])
            .ToList();

        Status = TableText.Copy(TableHeaders, rows);
    }

    private void Export()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "CSV file (*.csv)|*.csv",
            FileName = "object-search-all-environments.csv"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            // The same object in three environments is three rows that only these columns tell apart.
            var rows = RowsView.Cast<GlobalSearchRow>().ToList();
            CsvExporter.Write(
                dialog.FileName,
                rows.Select(r => (r.Item, (IReadOnlyList<string?>)new[] { r.Environment, r.Source.EnvironmentUrl, r.Solution })),
                ExportLeadingHeaders);

            Status = $"Exported {rows.Count:N0} row(s) to {dialog.FileName}.";
        }
        catch (Exception ex)
        {
            Status = "Could not export - " + ex.Message;
        }
    }
}
