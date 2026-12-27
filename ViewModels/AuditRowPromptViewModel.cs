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
/// It says which environment the history is read from, as that tab's own environment line, and -
/// as the link is typed - whether any tab is connected to the link's environment. When none is, it
/// says so once and Show becomes "Connect and show history", so a link is never lost to a tab
/// that cannot read it.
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

    /// <summary>The tab a table and id are read in, for the "Reads from" environment line.</summary>
    public object? CurrentSession { get; init; }

    /// <summary>The connected tab for an environment's host, for the "Reads from" line; null when none is connected.</summary>
    public Func<string, object?>? SessionFor { get; init; }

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
            OnPropertyChanged(nameof(ReadsFrom));
            OnPropertyChanged(nameof(ReadsFromSession));
            OnPropertyChanged(nameof(UnconnectedHost));
            OnPropertyChanged(nameof(CanConnect));
            OnPropertyChanged(nameof(NotConnected));
            OnPropertyChanged(nameof(ShowLabel));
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

    /// <summary>The host a link names, or null while there is no link or it names no environment yet.</summary>
    private string? LinkHost =>
        UsesLink && RecordReference.TryParse(Link, out var reference, out _) ? reference!.Host : null;

    /// <summary>
    /// Where the history will be read: the tab a link's environment is open in, or this tab for a
    /// table and id. Empty while a link names no row yet, and when no tab is connected to it -
    /// <see cref="NotConnected"/> says that.
    /// </summary>
    public string ReadsFrom
    {
        get
        {
            if (!UsesLink) return _currentEnvironment is { Length: > 0 } current ? $"Reads from {current}" : string.Empty;
            if (LinkHost is not { } host) return string.Empty;
            if (_tabFor is null) return $"Reads from {host}";
            return _tabFor(host) is { } tab ? $"Reads from {tab}" : string.Empty;
        }
    }

    /// <summary>The tab the history will be read in, shown as its environment line; null when it is not known.</summary>
    public object? ReadsFromSession
    {
        get
        {
            if (!UsesLink) return CurrentSession;
            return LinkHost is { } host ? SessionFor?.Invoke(host) : null;
        }
    }

    /// <summary>The link's environment when no tab is connected to it - so Show connects one first.</summary>
    public string? UnconnectedHost =>
        LinkHost is { } host && _tabFor is not null && _tabFor(host) is null ? host : null;

    /// <summary>The link is to an environment no tab is connected to, so Show connects a new tab to it.</summary>
    public bool CanConnect => UnconnectedHost is not null;

    /// <summary>Said once, in the dialog's notice, while the link's environment has no tab.</summary>
    public string NotConnected => UnconnectedHost is { } host
        ? $"No tab is connected to {host}. Connecting opens a new tab and shows the history there."
        : string.Empty;

    /// <summary>The dialog's main button: "Show audit history", or "Connect and show history" when no tab can read the link.</summary>
    public string ShowLabel => CanConnect ? "Connect and show history" : "Show audit history";

    /// <summary>They chose "Connect and show history": a new tab connects to the link's environment and shows the history there.</summary>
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

        // A link to an environment no tab can read is not shown here: the notice says so, and
        // the main button connects first (TryConnectInstead).
        return ConnectRequested || !CanConnect;
    }

    /// <summary>"Connect and show history": the row, to be read in a new tab connected to the link's environment.</summary>
    public bool TryConnectInstead(out RecordReference? reference)
    {
        ConnectRequested = true;
        if (TryGetReference(out reference) && reference!.Host is not null) return true;

        ConnectRequested = false;
        return false;
    }
}
