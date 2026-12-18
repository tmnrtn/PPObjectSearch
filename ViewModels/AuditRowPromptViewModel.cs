using System.Collections.ObjectModel;
using PPObjectSearch.Core;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Models;

namespace PPObjectSearch.ViewModels;

/// <summary>
/// Audit a row: which row's history to show. Either a link to it, which says everything - its
/// table, its id and its environment - or its table, chosen from the environment's tables, and
/// its id. A link, once given, is what is used; the table and id are then set aside. It opens
/// with no link and no id - only the table chosen last - so a row checked before is not offered again.
/// It says which environment the history is read from, and checks a tab is connected to a link's
/// environment before it closes, so a link is never lost to a tab that cannot read it.
/// </summary>
public sealed class AuditRowPromptViewModel : ObservableObject
{
    private readonly string? _currentEnvironment;
    private readonly Func<string, string?>? _tabFor;

    /// <param name="lastTable">The table chosen last time.</param>
    /// <param name="currentEnvironment">The name of the tab a table and id are read in.</param>
    /// <param name="tabFor">The name of the connected tab for an environment's host, or null when none is connected.</param>
    public AuditRowPromptViewModel(string? lastTable = null, string? currentEnvironment = null, Func<string, string?>? tabFor = null)
    {
        TableName = lastTable ?? string.Empty;
        _currentEnvironment = currentEnvironment;
        _tabFor = tabFor;
    }

    /// <summary>The environment's tables, for the table list - empty until read, and left empty if they cannot be.</summary>
    public ObservableCollection<EntitySummary> Tables { get; } = new();

    private string _link = string.Empty;
    /// <summary>A link to the row, from the browser or the Web API.</summary>
    public string Link
    {
        get => _link;
        set
        {
            if (!SetProperty(ref _link, value)) return;
            OnPropertyChanged(nameof(UsesLink));
            Problem = string.Empty;
            UnconnectedHost = null;
            OnPropertyChanged(nameof(ReadsFrom));
        }
    }

    private string _tableName = string.Empty;
    /// <summary>The table's logical name - chosen from the list, or typed.</summary>
    public string TableName
    {
        get => _tableName;
        set
        {
            if (SetProperty(ref _tableName, value)) Problem = string.Empty;
        }
    }

    private string _rowId = string.Empty;
    public string RowId
    {
        get => _rowId;
        set
        {
            if (SetProperty(ref _rowId, value)) Problem = string.Empty;
        }
    }

    /// <summary>A link has been given, so the table and id are not used.</summary>
    public bool UsesLink => !string.IsNullOrWhiteSpace(Link);

    /// <summary>
    /// Where the history will be read: the tab a link's environment is open in, or this tab for a
    /// table and id. Empty while a link names no row yet.
    /// </summary>
    public string ReadsFrom
    {
        get
        {
            if (!UsesLink) return _currentEnvironment is { Length: > 0 } current ? $"Reads from {current}" : string.Empty;
            if (!RecordReference.TryParse(Link, out var reference, out _) || reference!.Host is not { } host) return string.Empty;
            if (_tabFor is null) return $"Reads from {host}";
            return _tabFor(host) is { } tab ? $"Reads from {tab}" : $"No tab is connected to {host}";
        }
    }

    private string? _unconnectedHost;
    /// <summary>The link's environment, once Show found no tab connected to it - offered as "Connect to it".</summary>
    public string? UnconnectedHost
    {
        get => _unconnectedHost;
        private set
        {
            if (SetProperty(ref _unconnectedHost, value)) OnPropertyChanged(nameof(CanConnect));
        }
    }

    /// <summary>The link is to an environment no tab is connected to, so the dialog offers to connect one.</summary>
    public bool CanConnect => UnconnectedHost is not null;

    /// <summary>They chose "Connect to it": a new tab connects to the link's environment and shows the history there.</summary>
    public bool ConnectRequested { get; private set; }

    private string _problem = string.Empty;
    /// <summary>Why what was given does not name a row - shown under the fields.</summary>
    public string Problem { get => _problem; private set => SetProperty(ref _problem, value); }

    /// <summary>The environment's tables for the list, best effort: without them the table can still be typed.</summary>
    public async Task LoadTablesAsync(DataverseClient client, CancellationToken ct = default)
    {
        try
        {
            var tables = await client.GetEntitiesAsync(ct);
            Tables.Clear();
            foreach (var table in tables.OrderBy(t => t.LogicalName, StringComparer.OrdinalIgnoreCase)) Tables.Add(table);
        }
        catch (OperationCanceledException)
        {
            // The dialog closed first.
        }
        catch (Exception ex)
        {
            Services.Log.Warn("Tables for Audit a row could not be read", ex);
        }
    }

    /// <summary>
    /// The row the link names, or the table and id do - or false, with <see cref="Problem"/>
    /// saying what is missing or wrong.
    /// </summary>
    public bool TryGetReference(out RecordReference? reference)
    {
        var ok = UsesLink
            ? RecordReference.TryParse(Link, out reference, out var problem)
            : RecordReference.TryCreate(TableName, RowId, out reference, out problem);

        Problem = problem;
        if (!ok) return false;

        // A link to an environment no tab can read: say so here, with the link still in the box.
        if (reference!.Host is { } host && _tabFor is not null && _tabFor(host) is null && !ConnectRequested)
        {
            Problem = $"No tab is connected to {host}. Connect to it here, or connect a tab to it and try again.";
            UnconnectedHost = host;
            return false;
        }

        return true;
    }

    /// <summary>"Connect to it": the row, to be read in a new tab connected to the link's environment.</summary>
    public bool TryConnectInstead(out RecordReference? reference)
    {
        ConnectRequested = true;
        if (TryGetReference(out reference) && reference!.Host is not null) return true;

        ConnectRequested = false;
        return false;
    }
}
