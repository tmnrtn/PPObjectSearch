using System.Collections.ObjectModel;
using PPObjectSearch.Core;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Models;

namespace PPObjectSearch.ViewModels;

/// <summary>
/// Audit a row: which row's history to show. Either a link to it, which says everything - its
/// table, its id and its environment - or its table, chosen from the environment's tables, and
/// its id. A link, once given, is what is used; the table and id are then set aside.
/// </summary>
public sealed class AuditRowPromptViewModel : ObservableObject
{
    public AuditRowPromptViewModel(string? lastTable = null, string? clipboard = null)
    {
        TableName = lastTable ?? string.Empty;
        FillFrom(clipboard);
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

    private string _problem = string.Empty;
    /// <summary>Why what was given does not name a row - shown under the fields.</summary>
    public string Problem { get => _problem; private set => SetProperty(ref _problem, value); }

    /// <summary>
    /// Starts from the clipboard: a link goes in the link field; a table and id typed together,
    /// or an id alone, go in their own fields.
    /// </summary>
    private void FillFrom(string? clipboard)
    {
        var text = clipboard?.Trim() ?? string.Empty;
        if (text.Length == 0) return;

        if (RecordReference.TryParse(text, out var reference, out _))
        {
            if (reference!.Host is not null)
            {
                Link = text;
            }
            else
            {
                TableName = reference.Table;
                RowId = reference.Id.ToString();
            }
        }
        else if (Guid.TryParse(text.Trim('"', '\''), out var id))
        {
            RowId = id.ToString();
        }
    }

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
        return ok;
    }
}
