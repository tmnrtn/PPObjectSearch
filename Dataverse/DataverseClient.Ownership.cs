using PPObjectSearch.Models;

namespace PPObjectSearch.Dataverse;

/// <summary>A table whose rows each have an owner - a user or a team.</summary>
public sealed record OwnedTable(string LogicalName, string? DisplayName, string EntitySet, string PrimaryId)
{
    public string Label => string.IsNullOrWhiteSpace(DisplayName) ? LogicalName : $"{DisplayName} ({LogicalName})";
}

/// <summary>A flow, workflow or other process: what kind it is, whether it is on, and who owns it.</summary>
public sealed record OwnedProcess(Guid Id, string Name, int Category, bool IsOn, Guid? WorkflowIdUnique, string? Owner = null);

/// <summary>A row that names something - a plug-in step, a canvas app, a team - and whether it is on, where that applies.</summary>
public sealed record NamedRecord(Guid Id, string Name, bool? IsOn = null);

/// <summary>Who a user is outside Dataverse: their Entra object id, sign-in name and email.</summary>
public sealed record UserIdentity(Guid? ObjectId, string? DomainName, string? Email);

/// <summary>
/// Which rows a user or a team owns - the reads behind Owned records. Read-only. Only rows owned
/// by the principal itself count: a user's share of what their teams own is not theirs.
/// </summary>
public sealed partial class DataverseClient
{
    /// <summary>
    /// Every table with user or team ownership whose rows can be read. The activity pointer is left
    /// out: its rows are the emails, tasks and appointments counted in their own tables.
    /// </summary>
    public async Task<IReadOnlyList<OwnedTable>> GetOwnedTablesAsync(CancellationToken ct = default)
    {
        var url = EnvironmentUrl + ApiPath +
                  "EntityDefinitions?$select=LogicalName,DisplayName,EntitySetName,PrimaryIdAttribute,OwnershipType,TableType,IsPrivate";

        var tables = new List<OwnedTable>();

        await ForEachRowAsync(url, null, row =>
        {
            var logicalName = JsonHelper.GetString(row, "LogicalName");
            var entitySet = JsonHelper.GetString(row, "EntitySetName");

            if (string.IsNullOrWhiteSpace(logicalName) || string.IsNullOrWhiteSpace(entitySet)) return;
            if (JsonHelper.GetString(row, "OwnershipType") != "UserOwned") return;
            if (JsonHelper.GetBool(row, "IsPrivate") == true || JsonHelper.GetString(row, "TableType") == "Virtual") return;
            if (logicalName == "activitypointer") return;

            tables.Add(new OwnedTable(logicalName, ReadLabel(row, "DisplayName"), entitySet,
                JsonHelper.GetString(row, "PrimaryIdAttribute") ?? logicalName + "id"));
        }, ct).ConfigureAwait(false);

        tables.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase));
        return tables;
    }

    /// <summary>
    /// How many of a table's rows this user or team owns, exactly: an aggregate count, or past
    /// 50,000 rows the same page search a table's row count uses.
    /// </summary>
    public async Task<long> CountOwnedRowsAsync(OwnedTable table, Guid ownerId, CancellationToken ct = default)
    {
        var definition = new TableDefinition(table.LogicalName, table.EntitySet, table.PrimaryId, null);
        var filter = $"<filter><condition attribute='ownerid' operator='eq' value='{ownerId}' /></filter>";

        if (await TryAggregateCountAsync(definition, ct, filter).ConfigureAwait(false) is { } rows) return rows;

        var (pageRows, _) = await CountByPagesAsync(definition, null, ct, filter).ConfigureAwait(false);
        return pageRows;
    }

    // ---------------------------------------------------------------- what depends on an owner

    private const string ProcessSelect = "workflows?$select=workflowid,name,category,statecode,workflowidunique,_ownerid_value";

    /// <summary>The flows, workflows and other processes this user or team owns - definitions, not activations.</summary>
    public async Task<IReadOnlyList<OwnedProcess>> GetOwnedProcessesAsync(Guid ownerId, CancellationToken ct = default)
    {
        var processes = new List<OwnedProcess>();
        await ForEachRowAsync(EnvironmentUrl + ApiPath + ProcessSelect + $"&$filter=_ownerid_value eq {ownerId} and type eq 1",
            Annotations.Formatted, row => { if (ReadProcess(row) is { } process) processes.Add(process); }, ct).ConfigureAwait(false);
        return processes;
    }

    /// <summary>Every cloud flow in the environment, whoever owns it - definitions, without their (large) clientdata.</summary>
    public async Task<IReadOnlyList<OwnedProcess>> GetCloudFlowsAsync(CancellationToken ct = default)
    {
        var flows = new List<OwnedProcess>();
        await ForEachRowAsync(EnvironmentUrl + ApiPath + ProcessSelect + "&$filter=category eq 5 and type eq 1",
            Annotations.Formatted, row => { if (ReadProcess(row) is { } flow) flows.Add(flow); }, ct).ConfigureAwait(false);
        return flows;
    }

    private static OwnedProcess? ReadProcess(System.Text.Json.JsonElement row) =>
        Guid.TryParse(JsonHelper.GetString(row, "workflowid"), out var id)
            ? new OwnedProcess(id, JsonHelper.GetString(row, "name") ?? id.ToString(), JsonHelper.GetInt(row, "category") ?? -1,
                // statecode 1 is Activated: a flow that is on, a workflow that runs.
                JsonHelper.GetInt(row, "statecode") == 1,
                ParseGuid(JsonHelper.GetString(row, "workflowidunique")),
                JsonHelper.GetString(row, "_ownerid_value@OData.Community.Display.V1.FormattedValue"))
            : null;

    /// <summary>The connection references this user or team owns.</summary>
    public async Task<IReadOnlyList<ConnectionReferenceInfo>> GetOwnedConnectionReferencesAsync(Guid ownerId, CancellationToken ct = default)
    {
        var references = new List<ConnectionReferenceInfo>();
        await ReadConnectionReferencesAsync(ConnectionReferenceSelect + $"&$filter=_ownerid_value eq {ownerId}", references, ct)
            .ConfigureAwait(false);
        return references;
    }

    /// <summary>The connection references bound to any of these connections, whoever owns them - twenty-five connections to a request.</summary>
    public async Task<IReadOnlyList<ConnectionReferenceInfo>> GetConnectionReferencesBoundToAsync(
        IEnumerable<string> connectionIds, CancellationToken ct = default)
    {
        var references = new List<ConnectionReferenceInfo>();

        foreach (var chunk in connectionIds.Distinct(StringComparer.OrdinalIgnoreCase).Chunk(25))
        {
            await ReadConnectionReferencesAsync(
                ConnectionReferenceSelect + "&$filter=" +
                Uri.EscapeDataString(string.Join(" or ", chunk.Select(c => $"connectionid eq '{c.Replace("'", "''")}'"))),
                references, ct).ConfigureAwait(false);
        }

        return references;
    }

    /// <summary>The canvas apps this user or team owns.</summary>
    public Task<IReadOnlyList<NamedRecord>> GetOwnedCanvasAppsAsync(Guid ownerId, CancellationToken ct = default) =>
        ReadNamedAsync($"canvasapps?$select=canvasappid,displayname,name&$filter=_ownerid_value eq {ownerId}",
            row => (JsonHelper.GetString(row, "canvasappid"), JsonHelper.GetString(row, "displayname") ?? JsonHelper.GetString(row, "name"), null), ct);

    /// <summary>The plug-in steps that run as this user, whoever triggers them - set to impersonate them.</summary>
    public Task<IReadOnlyList<NamedRecord>> GetStepsRunningAsAsync(Guid userId, CancellationToken ct = default) =>
        ReadNamedAsync($"sdkmessageprocessingsteps?$select=sdkmessageprocessingstepid,name,statecode&$filter=_impersonatinguserid_value eq {userId}",
            // statecode 0 is Enabled.
            row => (JsonHelper.GetString(row, "sdkmessageprocessingstepid"), JsonHelper.GetString(row, "name"), JsonHelper.GetInt(row, "statecode") == 0),
            ct);

    /// <summary>The teams this user is the administrator of.</summary>
    public Task<IReadOnlyList<NamedRecord>> GetTeamsAdministeredAsync(Guid userId, CancellationToken ct = default) =>
        ReadNamedAsync($"teams?$select=teamid,name&$filter=_administratorid_value eq {userId}",
            row => (JsonHelper.GetString(row, "teamid"), JsonHelper.GetString(row, "name"), null), ct);

    private async Task<IReadOnlyList<NamedRecord>> ReadNamedAsync(
        string query, Func<System.Text.Json.JsonElement, (string? Id, string? Name, bool? IsOn)> read, CancellationToken ct)
    {
        var records = new List<NamedRecord>();

        await ForEachRowAsync(EnvironmentUrl + ApiPath + query, null, row =>
        {
            var (id, name, isOn) = read(row);
            if (Guid.TryParse(id, out var guid)) records.Add(new NamedRecord(guid, string.IsNullOrWhiteSpace(name) ? guid.ToString() : name, isOn));
        }, ct).ConfigureAwait(false);

        return records.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>A user's Entra object id, sign-in name and email - what their connections are made under.</summary>
    public async Task<UserIdentity> GetUserIdentityAsync(Guid userId, CancellationToken ct = default)
    {
        using var doc = await GetJsonAsync(
            EnvironmentUrl + ApiPath + $"systemusers({userId})?$select=azureactivedirectoryobjectid,domainname,internalemailaddress",
            ct).ConfigureAwait(false);

        var row = doc.RootElement;
        return new UserIdentity(ParseGuid(JsonHelper.GetString(row, "azureactivedirectoryobjectid")),
            JsonHelper.GetString(row, "domainname"), JsonHelper.GetString(row, "internalemailaddress"));
    }
}
