using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Data;
using PPObjectSearch.Core;
using PPObjectSearch.Models;
using PPObjectSearch.Services;

namespace PPObjectSearch.ViewModels;

/// <summary>
/// "Something broke yesterday - what changed?" Components modified recently, with who modified
/// them where the table records it, on one timeline with solution imports, upgrades and uninstalls.
/// </summary>
public sealed class ChangesViewModel : ObservableObject, IDisposable
{
    /// <summary>The type filter's first choice, which filters nothing.</summary>
    private const string AllTypes = "All types";

    private readonly EnvironmentSessionViewModel _session;
    private CancellationTokenSource? _cts;

    /// <summary>Stops a read still running when the window closes; nobody is left to read the answer.</summary>
    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    public ChangesViewModel(EnvironmentSessionViewModel session)
    {
        _session = session;
        EntriesView = (ListCollectionView)CollectionViewSource.GetDefaultView(Entries);
        EntriesView.Filter = o => o is ChangeEntry e &&
                                  (!UnmanagedOnly || (!e.IsSolutionOperation && !e.IsManaged)) &&
                                  MatchesType(e);

        RefreshCommand = new AsyncRelayCommand(_ => LoadAsync(), _ => !IsBusy);
        CancelCommand = new RelayCommand(_ => _cts?.Cancel(), _ => IsBusy);
        ExportCsvCommand = new RelayCommand(_ => Export(markdown: false), _ => Entries.Count > 0);
        ExportMarkdownCommand = new RelayCommand(_ => Export(markdown: true), _ => Entries.Count > 0);
        CopyTableCommand = new RelayCommand(_ => CopyTable(), _ => ShownCount > 0);
        NoticeCommand = new RelayCommand(_ => UnmanagedOnly = false, _ => UnmanagedOnly);
        OpenCommand = new RelayCommand(p => Open(p as ChangeEntry ?? SelectedEntry), p => (p as ChangeEntry ?? SelectedEntry)?.Item is not null);
        AuditCommand = new RelayCommand(p => OpenAudit(p as ChangeEntry ?? SelectedEntry), p => HasAudit(p as ChangeEntry ?? SelectedEntry));
    }

    public string Title => $"Recent changes — {_session.Title}";

    private bool MatchesType(ChangeEntry e) =>
        SelectedType is null or AllTypes || e.Type.StartsWith(SelectedType, StringComparison.Ordinal);

    /// <summary>The tab the window was opened from, for its environment line.</summary>
    public EnvironmentSessionViewModel Session => _session;

    public ObservableCollection<ChangeEntry> Entries { get; } = new();
    public ListCollectionView EntriesView { get; }
    public ObservableCollection<string> Types { get; } = new() { AllTypes };

    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ExportCsvCommand { get; }
    public RelayCommand ExportMarkdownCommand { get; }
    public RelayCommand CopyTableCommand { get; }
    public RelayCommand OpenCommand { get; }

    /// <summary>The notice's action: clears Unmanaged only to show the changes it hides.</summary>
    public RelayCommand NoticeCommand { get; }

    /// <summary>Who changed a flow's state, a step's state or a variable's value, from Dataverse auditing.</summary>
    public RelayCommand AuditCommand { get; }

    public IReadOnlyList<string> Ranges { get; } = ["Last 24 hours", "Last 7 days", "Last 30 days"];

    private string _range = "Last 7 days";
    public string Range
    {
        get => _range;
        set
        {
            if (SetProperty(ref _range, value)) _ = LoadAsync();
        }
    }

    internal static TimeSpan Span(string range) => range switch
    {
        "Last 24 hours" => TimeSpan.FromDays(1),
        "Last 30 days" => TimeSpan.FromDays(30),
        _ => TimeSpan.FromDays(7)
    };

    private string? _selectedType = AllTypes;
    public string? SelectedType
    {
        get => _selectedType;
        set
        {
            if (SetProperty(ref _selectedType, value)) Refresh();
        }
    }

    private bool _unmanagedOnly;
    /// <summary>Direct customisations - the usual cause of drift.</summary>
    public bool UnmanagedOnly
    {
        get => _unmanagedOnly;
        set
        {
            if (!SetProperty(ref _unmanagedOnly, value)) return;
            NoticeCommand.RaiseCanExecuteChanged();
            Refresh();
        }
    }

    /// <summary>The changes of the chosen type that Unmanaged only hides: managed ones and solution operations.</summary>
    public int HiddenByUnmanagedOnly => UnmanagedOnly
        ? Entries.Count(e => MatchesType(e) && (e.IsSolutionOperation || e.IsManaged))
        : 0;

    /// <summary>"4 changes hidden by Unmanaged only" - the line above the list; empty when it hides nothing.</summary>
    public string Notice => HiddenByUnmanagedOnly switch
    {
        0 => string.Empty,
        1 => "1 change hidden by Unmanaged only - managed, or a solution operation",
        var n => $"{n:N0} changes hidden by Unmanaged only - managed, or solution operations"
    };

    public string NoticeAction => "Show them";
    public string NoticeToolTip => "Clear Unmanaged only";

    private ChangeEntry? _selectedEntry;
    public ChangeEntry? SelectedEntry
    {
        get => _selectedEntry;
        set
        {
            if (!SetProperty(ref _selectedEntry, value)) return;
            OpenCommand.RaiseCanExecuteChanged();
            AuditCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(SelectedHasAudit));
        }
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            RefreshCommand.RaiseCanExecuteChanged();
            CancelCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(EmptyHeading));
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    private string _status = string.Empty;
    public string Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(StatusLine));
        }
    }

    private string _loadError = string.Empty;
    /// <summary>Why the last read failed - the empty state's failed branch; empty when it did not.</summary>
    public string LoadError
    {
        get => _loadError;
        private set
        {
            if (!SetProperty(ref _loadError, value)) return;
            OnPropertyChanged(nameof(EmptyHeading));
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    private string _readSummary = string.Empty;
    /// <summary>"Read 214 component changes and 3 solution operations in 2.4 s".</summary>
    public string ReadSummary
    {
        get => _readSummary;
        private set
        {
            if (SetProperty(ref _readSummary, value)) OnPropertyChanged(nameof(StatusLine));
        }
    }

    /// <summary>The status bar's left side: what is happening, else what the last read covered.</summary>
    public string StatusLine => string.IsNullOrEmpty(Status) ? ReadSummary : Status;

    private string _warnings = string.Empty;
    /// <summary>A read cut short, or solution history that could not be read - the warning banner.</summary>
    public string Warnings
    {
        get => _warnings;
        private set => SetProperty(ref _warnings, value);
    }

    /// <summary>The changes the type and unmanaged filters let through.</summary>
    public int ShownCount => EntriesView.Count;

    public string CountLabel => $"{ShownCount:N0} change{(ShownCount == 1 ? string.Empty : "s")}";

    public bool HasEntries => ShownCount > 0;

    /// <summary>Why the list is empty and what to change - shown in its place.</summary>
    public string EmptyHeading => (Entries.Count > 0, IsBusy) switch
    {
        (_, true) => "Reading changes…",
        _ when LoadError.Length > 0 => "The changes were not read",
        (true, _) => "Nothing matches",
        _ => "No changes"
    };

    public string EmptyText => (Entries.Count > 0, IsBusy) switch
    {
        (_, true) => $"Components changed and solutions imported in the {Range.ToLowerInvariant()} are being read.",
        _ when LoadError.Length > 0 => LoadError,
        (true, _) when UnmanagedOnly => "No change matches the type and Unmanaged only. Choose All types, or clear Unmanaged only.",
        (true, _) => "No change matches the type. Choose All types.",
        _ => $"Nothing was changed, imported or uninstalled in the {Range.ToLowerInvariant()}. Try a longer time range."
    };

    private DateTimeOffset _since;

    public async Task LoadAsync()
    {
        if (_session.Client is not { } client) return;

        var defaultSolution = _session.Solutions.FirstOrDefault(s => s.IsDefaultSolution);
        if (defaultSolution is null)
        {
            Status = "The default solution is not listed in this tab, so the environment's changes cannot be read.";
            return;
        }

        var superseded = _cts;
        var cts = _cts = new CancellationTokenSource();
        if (superseded is not null) await superseded.CancelAsync();
        LoadError = string.Empty;
        IsBusy = true;
        _since = DateTimeOffset.Now - Span(Range);

        try
        {
            Status = "Reading components changed since " + _since.ToString("yyyy-MM-dd HH:mm") + "…";
            var clock = Stopwatch.StartNew();
            var notes = new List<string>();
            var changed = await client.GetRecentlyChangedAsync(defaultSolution.SolutionId, _since, cts.Token);

            Status = $"Reading who changed {changed.Count:N0} component(s)…";
            var by = await client.GetModifiedByAsync(changed, cts.Token);

            var history = await ReadHistoryAsync(client, notes, cts.Token);

            if (cts.IsCancellationRequested) return;

            Entries.Clear();
            foreach (var entry in ChangeTimeline.Build(changed, by, history, _since)) Entries.Add(entry);

            ListTypes();
            Refresh();

            if (changed.IsTruncated)
            {
                notes.Add($"Only the newest {Dataverse.DataverseClient.MaxRecentChanges:N0} changed components were read - " +
                          "older changes in this time range are not listed. Choose a shorter time range to see them all.");
            }
            Warnings = string.Join(Environment.NewLine, notes);

            var components = Entries.Count(e => !e.IsSolutionOperation);
            var operations = Entries.Count(e => e.IsSolutionOperation);
            ReadSummary = $"Read {components:N0} component change{(components == 1 ? string.Empty : "s")} and " +
                          $"{operations:N0} solution operation{(operations == 1 ? string.Empty : "s")} " +
                          $"in the {Range.ToLowerInvariant()} in {clock.Elapsed.TotalSeconds:0.0} s";
            Status = string.Empty;
        }
        catch (OperationCanceledException)
        {
            Status = "Stopped.";
        }
        catch (Exception ex)
        {
            LoadError = ex.Message;
            Status = "Could not read the changes - " + ex.Message;
        }
        finally
        {
            // Only a newer read keeps the flag; a closed window (no source left) clears it too.
            if (_cts is null || ReferenceEquals(_cts, cts)) IsBusy = false;
            ExportCsvCommand.RaiseCanExecuteChanged();
            ExportMarkdownCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>Solution history, or none - with a note why - where it cannot be read; the component changes still show.</summary>
    private static async Task<IReadOnlyList<SolutionHistoryEntry>> ReadHistoryAsync(
        Dataverse.DataverseClient client, List<string> notes, CancellationToken ct)
    {
        try
        {
            return await client.GetSolutionHistoryAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Warn("Solution history could not be read for the timeline", ex);
            notes.Add("Solution history could not be read, so imports, upgrades and uninstalls are missing from the timeline - " + ex.Message);
            return Array.Empty<SolutionHistoryEntry>();
        }
    }

    /// <summary>The types the entries have, keeping the chosen one where it is still among them.</summary>
    private void ListTypes()
    {
        var previous = SelectedType;
        Types.Clear();
        Types.Add(AllTypes);
        foreach (var type in Entries.Select(e => e.IsSolutionOperation ? e.Type : e.Item!.ComponentTypeName)
                     .Distinct().OrderBy(t => t, StringComparer.CurrentCultureIgnoreCase))
        {
            Types.Add(type);
        }
        _selectedType = Types.Contains(previous ?? string.Empty) ? previous : AllTypes;
        OnPropertyChanged(nameof(SelectedType));
    }

    private void Refresh()
    {
        EntriesView.Refresh();
        OnPropertyChanged(nameof(ShownCount));
        OnPropertyChanged(nameof(CountLabel));
        OnPropertyChanged(nameof(HasEntries));
        OnPropertyChanged(nameof(EmptyHeading));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(HiddenByUnmanagedOnly));
        OnPropertyChanged(nameof(Notice));
        CopyTableCommand.RaiseCanExecuteChanged();
    }

    private void Open(ChangeEntry? entry)
    {
        if (entry?.Item is { } item) _session.OpenDetails(item);
    }

    internal static bool HasAudit(ChangeEntry? entry) => entry?.Item is { HasAuditHistory: true };

    /// <summary>The row menu offers audit history only for the rows that have one.</summary>
    public bool SelectedHasAudit => HasAudit(SelectedEntry);

    private void OpenAudit(ChangeEntry? entry)
    {
        if (HasAudit(entry)) _session.ShowAuditHistory(entry!.Item);
    }

    private static readonly string[] Headers = ["When", "Kind", "What", "Type", "Modified by", "Result", "State"];

    /// <summary>A change's values in the order of <see cref="Headers"/>, as the CSV and the copied table have them.</summary>
    private static string?[] Cells(ChangeEntry e) =>
        [e.When.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), e.Kind, e.What, e.Type, e.By, e.Detail, e.ManagedLabel];

    /// <summary>The changes shown, tab-separated with a header row, to paste into a spreadsheet.</summary>
    private void CopyTable() =>
        Status = TableText.Copy(Headers, EntriesView.Cast<ChangeEntry>().Select(e => (IEnumerable<string?>)Cells(e)).ToList());

    private void Export(bool markdown)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = markdown ? "Markdown (*.md)|*.md" : "CSV file (*.csv)|*.csv",
            FileName = $"changes-{_session.Title}.{(markdown ? "md" : "csv")}".Replace(' ', '-')
        };
        if (dialog.ShowDialog() != true) return;

        var shown = EntriesView.Cast<ChangeEntry>().ToList();

        try
        {
            if (markdown)
            {
                File.WriteAllText(dialog.FileName, ChangeTimeline.ToMarkdown(shown, _session.Title, _since));
            }
            else
            {
                CsvExporter.WriteLines(dialog.FileName,
                    shown.Select(e => CsvExporter.Line(Cells(e))).Prepend(CsvExporter.Line(Headers)));
            }

            Status = $"Exported {shown.Count:N0} line(s) to {dialog.FileName}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "Could not export - " + ex.Message;
        }
    }
}
