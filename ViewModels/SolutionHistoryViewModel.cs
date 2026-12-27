using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Data;
using PPObjectSearch.Core;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Models;

namespace PPObjectSearch.ViewModels;

/// <summary>The segmented filter above the history.</summary>
public enum SolutionHistoryFilter
{
    All,
    Imports,
    Uninstalls,
    Exports,
    Failed
}

/// <summary>
/// What has been done to an environment's solutions - imports, upgrades, uninstalls, exports and
/// publishes - from msdyn_solutionhistory, the same record the maker portal's Solution history shows.
/// </summary>
public sealed class SolutionHistoryViewModel : ObservableObject
{
    private readonly DataverseClient _client;

    public SolutionHistoryViewModel(EnvironmentSessionViewModel session, DataverseClient client)
    {
        Session = session;
        _client = client;

        EntriesView = (ListCollectionView)CollectionViewSource.GetDefaultView(Entries);
        EntriesView.Filter = Filter;

        RefreshCommand = new AsyncRelayCommand(_ => LoadAsync());
        ExportCommand = new RelayCommand(_ => Export(), _ => EntriesView.Count > 0);
        CopyRowsCommand = new RelayCommand(_ => CopyRows(), _ => EntriesView.Count > 0);
        ImportLogCommand = new RelayCommand(_ => OpenImportLog(SelectedEntry), _ => SelectedEntry is not null);
        OpenRowCommand = new RelayCommand(p => OpenImportLog(RowOf(p)), p => IsImport(RowOf(p)));
        ClearFiltersCommand = new RelayCommand(_ => ClearFilters());
        ShowImportLog = entry => new Views.ImportLogView { DataContext = new ImportLogViewModel(Session, _client, entry) }.Open();
    }

    /// <summary>
    /// Where to save the export, from the suggested file name - null when the user cancels. Asks
    /// with a dialog; replaced in tests.
    /// </summary>
    internal Func<string, string?> ChooseExportFile { get; set; } = suggested =>
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "CSV file (*.csv)|*.csv", FileName = suggested };
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    };

    /// <summary>The selected operation's import log - every component's result, error and timing.</summary>
    public RelayCommand ImportLogCommand { get; }

    /// <summary>Enter or a double-click on a row: an import's log - other operations keep none.</summary>
    public RelayCommand OpenRowCommand { get; }

    /// <summary>Opens an operation's import log; replaced in tests.</summary>
    internal Action<SolutionHistoryEntry> ShowImportLog { get; set; }

    private SolutionHistoryEntry? RowOf(object? parameter) => parameter as SolutionHistoryEntry ?? SelectedEntry;

    private static bool IsImport(SolutionHistoryEntry? entry) => entry is { OperationCode: 0 };

    private void OpenImportLog(SolutionHistoryEntry? entry)
    {
        if (entry is not null) ShowImportLog(entry);
    }

    public EnvironmentSessionViewModel Session { get; }

    public string Title => $"Solution history — {Session.Title}";

    public ObservableCollection<SolutionHistoryEntry> Entries { get; } = new();
    public ListCollectionView EntriesView { get; }

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand CopyRowsCommand { get; }

    /// <summary>Clears the search and the segmented filter - offered when they hide every operation.</summary>
    public RelayCommand ClearFiltersCommand { get; }

    private SolutionHistoryEntry? _selectedEntry;
    public SolutionHistoryEntry? SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            if (SetProperty(ref _selectedEntry, value)) ImportLogCommand.RaiseCanExecuteChanged();
        }
    }

    private SolutionHistoryFilter _filter;
    public SolutionHistoryFilter StatusFilter
    {
        get => _filter;
        set
        {
            if (SetProperty(ref _filter, value)) Refresh();
        }
    }

    private string _searchText = string.Empty;
    public string SearchText
    {
        get => _searchText;
        set
        {
            if (SetProperty(ref _searchText, value)) Refresh();
        }
    }

    private int _countAll, _countImports, _countUninstalls, _countExports, _countFailed;
    public int CountAll { get => _countAll; private set => SetProperty(ref _countAll, value); }
    public int CountImports { get => _countImports; private set => SetProperty(ref _countImports, value); }
    public int CountUninstalls { get => _countUninstalls; private set => SetProperty(ref _countUninstalls, value); }
    public int CountExports { get => _countExports; private set => SetProperty(ref _countExports, value); }
    public int CountFailed { get => _countFailed; private set => SetProperty(ref _countFailed, value); }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value)) RaiseEmpty();
        }
    }

    private string _loadError = string.Empty;
    /// <summary>Why the history could not be read; empty when it was, or while reading.</summary>
    public string LoadError
    {
        get => _loadError;
        private set
        {
            if (SetProperty(ref _loadError, value)) RaiseEmpty();
        }
    }

    /// <summary>The history has been read at least once.</summary>
    private bool _read;

    /// <summary>No operation showing - none recorded, none matching, or none read - so the empty state takes the grid's place.</summary>
    public bool IsEmpty => EntriesView.Count == 0;

    /// <summary>The search or the segmented filter hides every operation there is.</summary>
    public bool CanClearFilters => !IsBusy && Entries.Count > 0 && EntriesView.Count == 0;

    /// <summary>Why the list is empty and what to change - shown in its place.</summary>
    public string EmptyHeading => this switch
    {
        { IsBusy: true } => "Reading the solution history…",
        { LoadError.Length: > 0 } => "The solution history was not read",
        { CanClearFilters: true } => "No operations match",
        _ when !_read => "Not read yet",
        _ => "No solution operations recorded"
    };

    public string EmptyText => this switch
    {
        { IsBusy: true } => "Imports, upgrades, uninstalls, exports and publishes, as the maker portal's Solution history keeps them.",
        { LoadError.Length: > 0 } => string.Empty,
        { CanClearFilters: true } => "Nothing shown matches the search and the filter above.",
        _ when !_read => "Refresh (F5) to read it.",
        _ => "This environment keeps no record of a solution imported, uninstalled, exported or published."
    };

    private void RaiseEmpty()
    {
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CanClearFilters));
        OnPropertyChanged(nameof(EmptyHeading));
        OnPropertyChanged(nameof(EmptyText));
    }

    private void ClearFilters()
    {
        _searchText = string.Empty;
        _filter = SolutionHistoryFilter.All;
        OnPropertyChanged(nameof(SearchText));
        OnPropertyChanged(nameof(StatusFilter));
        Refresh();
    }

    private string _status = "Loading solution history…";
    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    private string _summary = string.Empty;
    public string Summary
    {
        get => _summary;
        private set => SetProperty(ref _summary, value);
    }

    public async Task LoadAsync()
    {
        LoadError = string.Empty;
        IsBusy = true;
        Status = "Loading solution history…";

        try
        {
            var entries = await _client.GetSolutionHistoryAsync();

            Entries.Clear();
            foreach (var entry in entries) Entries.Add(entry);
            _read = true;

            Refresh();
            SelectedEntry = EntriesView.Cast<SolutionHistoryEntry>().FirstOrDefault();

            var failed = Entries.Count(e => e.Outcome == RunOutcome.Failed);
            var oldest = Entries.Where(e => e.StartTime is not null).Select(e => e.StartTime!.Value).DefaultIfEmpty().Min();

            var recent = Entries.Count >= DataverseClient.MaxSolutionHistory ? " (the most recent)" : string.Empty;
            var since = oldest == default ? "." : $" back to {oldest:yyyy-MM-dd}.";
            var failures = failed > 0 ? $" {failed:N0} failed." : string.Empty;
            Status = Entries.Count == 0
                ? "No solution operations recorded."
                : $"{Entries.Count:N0} operation(s){recent}{since}{failures}";
        }
        catch (Exception ex)
        {
            Status = "Could not read the solution history - " + ex.Message;
            LoadError = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void Refresh()
    {
        EntriesView.Refresh();

        var searched = Entries.Where(MatchesSearch).ToList();
        CountAll = searched.Count;
        CountImports = searched.Count(e => e.OperationCode == 0);
        CountUninstalls = searched.Count(e => e.OperationCode == 1);
        CountExports = searched.Count(e => e.OperationCode is 2 or 10);
        CountFailed = searched.Count(e => e.Outcome == RunOutcome.Failed);

        Summary = $"{EntriesView.Count:N0} of {Entries.Count:N0}";
        ExportCommand.RaiseCanExecuteChanged();
        CopyRowsCommand.RaiseCanExecuteChanged();
        RaiseEmpty();
    }

    private bool Filter(object obj) =>
        obj is SolutionHistoryEntry entry &&
        MatchesSearch(entry) &&
        StatusFilter switch
        {
            SolutionHistoryFilter.Imports => entry.OperationCode == 0,
            SolutionHistoryFilter.Uninstalls => entry.OperationCode == 1,
            SolutionHistoryFilter.Exports => entry.OperationCode is 2 or 10,
            SolutionHistoryFilter.Failed => entry.Outcome == RunOutcome.Failed,
            _ => true
        };

    private bool MatchesSearch(SolutionHistoryEntry entry) =>
        Array.TrueForAll(
            SearchText.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            term => entry.SearchText.Contains(term, StringComparison.OrdinalIgnoreCase));

    private static readonly string[] Columns =
        ["Result", "Solution", "Version", "Operation", "Sub operation", "Managed", "Publisher", "Started", "Ended", "Duration (s)", "Error code", "Exception"];

    /// <summary>The operations shown, a row of values each, in the order of <see cref="Columns"/>.</summary>
    private List<string?[]> ShownRows()
    {
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        return EntriesView.Cast<SolutionHistoryEntry>().Select(e => new[]
        {
            e.ResultLabel, e.SolutionName, e.Version, e.Operation, e.SubOperation, e.ManagedLabel, e.PublisherName,
            e.StartTime?.ToString("yyyy-MM-dd HH:mm:ss", invariant), e.EndTime?.ToString("yyyy-MM-dd HH:mm:ss", invariant),
            e.TotalSeconds?.ToString(invariant), e.ErrorCode, e.ExceptionMessage
        }).ToList();
    }

    /// <summary>The operations shown, as a table to paste into a spreadsheet.</summary>
    private void CopyRows() => Status = Services.TableText.Copy(Columns, ShownRows());

    private void Export()
    {
        if (ChooseExportFile($"solution-history-{Session.Title}.csv".Replace(' ', '-')) is not { } path) return;

        try
        {
            var rows = ShownRows();
            Services.CsvExporter.WriteLines(path, rows.Select(Services.CsvExporter.Line).Prepend(Services.CsvExporter.Line(Columns)));
            Status = $"Exported {rows.Count:N0} operation(s) to {path}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "Could not export - " + ex.Message;
        }
    }
}
