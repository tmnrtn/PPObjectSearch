using System.Collections.Concurrent;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Models;

namespace PPObjectSearch.Services;

/// <summary>
/// Something that depends on a user or a team - a flow they own, a connection they made, a
/// plug-in step that runs as them - and how. Or, with <see cref="Error"/>, a kind of thing that
/// could not be checked, and why.
/// </summary>
public sealed class OwnerDependent
{
    /// <summary>"Cloud flow", "Connection", "Plug-in step"...</summary>
    public required string Kind { get; init; }
    public required string Name { get; init; }

    /// <summary>How it depends on the owner - "Owned by them", "Uses their connection 'Outlook'"...</summary>
    public required string Why { get; init; }

    /// <summary>"On", "Off", "Connected", "Error"... - or null where there is nothing to say.</summary>
    public string? State { get; init; }

    /// <summary>The state is a problem already: off, disabled, or a connection in error.</summary>
    public bool IsStateBad { get; init; }

    /// <summary>What opens its details - null for a connection or a team, which have none here.</summary>
    public SolutionComponentItem? Item { get; init; }

    public string? Error { get; init; }
    public bool Failed => Error is not null;

    public Guid Id { get; init; }

    /// <summary>Where its kind sorts: the things that break first when the owner goes come first.</summary>
    internal int Order { get; init; }
}

/// <summary>What depends on an owner, and - for a user - whether every connection could be seen.</summary>
public sealed record OwnerDependentsResult(IReadOnlyList<OwnerDependent> Items, string? ConnectionsNote)
{
    public int Found => Items.Count(i => !i.Failed);
}

/// <summary>
/// What depends on a user or a team beyond the rows they own: the flows, workflows, connection
/// references and canvas apps they own; and, for a user, the connections they made, the
/// connection references bound to those and the cloud flows that use them, the plug-in steps
/// that run as them and the teams they administer. Read-only. Each kind is read on its own, so
/// one that cannot be read is listed with why rather than ending the rest.
/// </summary>
public static class OwnerDependents
{
    private const int ProcessType = 29;
    private const int PluginStepType = 92;
    private const int CanvasAppType = 300;
    private const int ConnectionReferenceType = 10029;

    /// <summary>Flow definitions read together - a chunk of fifty is five requests.</summary>
    private const int DefinitionChunksAtOnce = 4;

    // Kinds in the order they are listed: what fails soonest when the owner leaves first.
    private const int ConnectionOrder = 0;
    private const int FlowOrder = 1;
    private const int ReferenceOrder = 2;
    private const int StepOrder = 3;
    private const int ProcessOrder = 4;
    private const int AppOrder = 5;
    private const int TeamOrder = 6;

    private const string OwnedByThem = "Owned by them";

    public static async Task<OwnerDependentsResult> FindAsync(
        DataverseClient client, Guid ownerId, bool isTeam, string? environmentId, CancellationToken ct = default)
    {
        var found = new Found();
        string? connectionsNote = null;

        var reads = new List<Task>
        {
            Read(found, "Flows and workflows", ProcessOrder, () => AddOwnedProcessesAsync(client, ownerId, found, ct)),
            Read(found, "Connection references", ReferenceOrder, () => AddOwnedReferencesAsync(client, ownerId, found, ct)),
            Read(found, "Canvas apps", AppOrder, () => AddOwnedCanvasAppsAsync(client, ownerId, found, ct))
        };

        if (!isTeam)
        {
            reads.Add(Read(found, "Plug-in steps", StepOrder, () => AddStepsRunningAsAsync(client, ownerId, found, ct)));
            reads.Add(Read(found, "Teams", TeamOrder, () => AddTeamsAdministeredAsync(client, ownerId, found, ct)));
            reads.Add(Read(found, "Connections", ConnectionOrder, async () =>
            {
                connectionsNote = await FindConnectionsAsync(client, ownerId, environmentId, found, ct).ConfigureAwait(false);
            }));
        }

        await Task.WhenAll(reads).ConfigureAwait(false);

        return new OwnerDependentsResult(found.Merged(), connectionsNote);
    }

    private static async Task AddOwnedProcessesAsync(DataverseClient client, Guid ownerId, Found found, CancellationToken ct)
    {
        foreach (var process in await client.GetOwnedProcessesAsync(ownerId, ct).ConfigureAwait(false))
        {
            found.Add(ProcessDependent(process, OwnedByThem));
        }
    }

    private static async Task AddOwnedReferencesAsync(DataverseClient client, Guid ownerId, Found found, CancellationToken ct)
    {
        foreach (var reference in await client.GetOwnedConnectionReferencesAsync(ownerId, ct).ConfigureAwait(false))
        {
            found.Add(ReferenceDependent(reference, OwnedByThem,
                reference.HasConnection ? "Has connection" : "No connection", !reference.HasConnection));
        }
    }

    private static async Task AddOwnedCanvasAppsAsync(DataverseClient client, Guid ownerId, Found found, CancellationToken ct)
    {
        foreach (var app in await client.GetOwnedCanvasAppsAsync(ownerId, ct).ConfigureAwait(false))
        {
            found.Add(new OwnerDependent
            {
                Kind = "Canvas app", Name = app.Name, Why = OwnedByThem, Id = app.Id, Order = AppOrder,
                Item = Item(app.Id, CanvasAppType, app.Name)
            });
        }
    }

    private static async Task AddStepsRunningAsAsync(DataverseClient client, Guid userId, Found found, CancellationToken ct)
    {
        foreach (var step in await client.GetStepsRunningAsAsync(userId, ct).ConfigureAwait(false))
        {
            found.Add(new OwnerDependent
            {
                Kind = "Plug-in step", Name = step.Name, Why = "Runs as them", Id = step.Id, Order = StepOrder,
                State = step.IsOn == false ? "Disabled" : "Enabled", IsStateBad = step.IsOn == false,
                Item = Item(step.Id, PluginStepType, step.Name)
            });
        }
    }

    private static async Task AddTeamsAdministeredAsync(DataverseClient client, Guid userId, Found found, CancellationToken ct)
    {
        foreach (var team in await client.GetTeamsAdministeredAsync(userId, ct).ConfigureAwait(false))
        {
            found.Add(new OwnerDependent
            {
                Kind = "Team", Name = team.Name, Why = "They are its administrator", Id = team.Id, Order = TeamOrder
            });
        }
    }

    /// <summary>
    /// The connections a user made, then what reaches them: the connection references bound to
    /// them, and the cloud flows that use them - through those references, or embedded. Says
    /// when only some of the environment's connections could be seen.
    /// </summary>
    private static async Task<string?> FindConnectionsAsync(
        DataverseClient client, Guid userId, string? environmentId, Found found, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(environmentId))
        {
            throw new InvalidOperationException("The environment id is not known, so the connections could not be read.");
        }

        var who = await client.GetUserIdentityAsync(userId, ct).ConfigureAwait(false);
        var (connections, note) = await ReadConnectionsAsync(client, environmentId, ct).ConfigureAwait(false);

        var theirs = connections.Where(c => IsMadeBy(c, who))
            .ToDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
        if (theirs.Count == 0) return note;

        foreach (var connection in theirs.Values)
        {
            found.Add(new OwnerDependent
            {
                Kind = "Connection", Name = ConnectionLabel(connection), Id = Guid.Empty, Order = ConnectionOrder,
                Why = "They made it - what uses it runs as them",
                State = ConnectionState(connection),
                IsStateBad = !connection.IsConnected
            });
        }

        var references = await client.GetConnectionReferencesBoundToAsync(theirs.Keys, ct).ConfigureAwait(false);
        foreach (var reference in references)
        {
            if (!theirs.TryGetValue(reference.ConnectionId ?? string.Empty, out var connection)) continue;
            found.Add(ReferenceDependent(reference, $"Bound to their connection {ConnectionLabel(connection)}",
                connection.Status, !connection.IsConnected));
        }

        await FindFlowsUsingAsync(client, theirs, references, found, ct).ConfigureAwait(false);
        return note;
    }

    /// <summary>
    /// Every connection in the environment, through the admin route; else the ones Power
    /// Automate lists for the signed-in account, with a note that others may be missed.
    /// </summary>
    private static async Task<(IReadOnlyList<ConnectionInfo> Connections, string? Note)> ReadConnectionsAsync(
        DataverseClient client, string environmentId, CancellationToken ct)
    {
        try
        {
            using var powerApps = client.CreatePowerAppsClient();
            return (await powerApps.GetAllConnectionsAsync(environmentId, ct).ConfigureAwait(false), null);
        }
        catch (PowerApps.PowerAppsException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized)
        {
            using var flows = client.CreatePowerAutomateClient();
            return (await flows.GetConnectionsAsync(environmentId, ct).ConfigureAwait(false),
                "Only the connections shared with you could be checked - an environment admin sees them all.");
        }
    }

    private static async Task FindFlowsUsingAsync(
        DataverseClient client, Dictionary<string, ConnectionInfo> theirs,
        IReadOnlyList<ConnectionReferenceInfo> references, Found found, CancellationToken ct)
    {
        var flows = await client.GetCloudFlowsAsync(ct).ConfigureAwait(false);
        if (flows.Count == 0) return;

        var referenceConnections = new Dictionary<string, ConnectionInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var reference in references)
        {
            if (theirs.TryGetValue(reference.ConnectionId ?? string.Empty, out var connection)) referenceConnections[reference.LogicalName] = connection;
        }

        var definitions = new ConcurrentDictionary<Guid, string>();
        await Parallel.ForEachAsync(flows.Select(f => f.Id).Chunk(50),
            new ParallelOptions { MaxDegreeOfParallelism = DefinitionChunksAtOnce, CancellationToken = ct },
            async (chunk, token) =>
            {
                foreach (var (id, definition) in await client.GetFlowDefinitionsAsync(chunk, token).ConfigureAwait(false))
                {
                    definitions[id] = definition;
                }
            }).ConfigureAwait(false);

        foreach (var flow in flows)
        {
            if (!definitions.TryGetValue(flow.Id, out var definition)) continue;

            var used = UsedConnections(definition, referenceConnections, theirs);
            if (used.Count == 0) continue;

            found.Add(ProcessDependent(flow,
                (used.Count == 1 ? "Uses their connection " : "Uses their connections ") + string.Join(", ", used.Select(ConnectionLabel)) +
                (flow.Owner is { Length: > 0 } owner ? $" - owned by {owner}" : string.Empty)));
        }
    }

    /// <summary>Which of the owner's connections a flow's definition reaches, through a connection reference or embedded.</summary>
    internal static IReadOnlyList<ConnectionInfo> UsedConnections(
        string? definition, IReadOnlyDictionary<string, ConnectionInfo> byReference, IReadOnlyDictionary<string, ConnectionInfo> byName)
    {
        var used = new List<ConnectionInfo>();

        foreach (var name in DataverseClient.ConnectionReferenceNames(definition))
        {
            if (byReference.TryGetValue(name, out var connection) && !used.Contains(connection)) used.Add(connection);
        }

        foreach (var name in DataverseClient.EmbeddedConnectionNames(definition))
        {
            if (byName.TryGetValue(name, out var connection) && !used.Contains(connection)) used.Add(connection);
        }

        return used;
    }

    /// <summary>Made by this user: by their Entra object id, or failing that their sign-in name or email.</summary>
    internal static bool IsMadeBy(ConnectionInfo connection, UserIdentity who) =>
        who.ObjectId is { } id && Guid.TryParse(connection.OwnerObjectId, out var made)
            ? made == id
            : Same(connection.Owner, who.DomainName) || Same(connection.Owner, who.Email) || Same(connection.OwnerEmail, who.Email);

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrWhiteSpace(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>"'svc@contoso.com' (shared_office365)" - a connection's name is usually its account, so the connector says which.</summary>
    internal static string ConnectionLabel(ConnectionInfo connection)
    {
        var connector = connection.ConnectorId is { Length: > 0 } api ? api[(api.LastIndexOf('/') + 1)..] : null;
        var name = connection.DisplayName is { Length: > 0 } display ? display : connection.Name;
        return connector is null ? $"'{name}'" : $"'{name}' ({connector})";
    }

    /// <summary>A connection's status, with its message when it has one.</summary>
    private static string? ConnectionState(ConnectionInfo connection)
    {
        if (connection.Status is not { Length: > 0 } status) return null;
        return connection.StatusMessage is { Length: > 0 } message ? $"{status} - {message}" : status;
    }

    private static OwnerDependent ProcessDependent(OwnedProcess process, string why) => new()
    {
        Kind = process.Category switch
        {
            5 => "Cloud flow",
            0 => "Classic workflow",
            _ => ComponentTypes.GetProcessCategoryName(process.Category) ?? "Process"
        },
        Name = process.Name,
        Why = why,
        Id = process.Id,
        Order = process.Category == 5 ? FlowOrder : ProcessOrder,
        State = process.IsOn ? "On" : "Off",
        IsStateBad = !process.IsOn,
        Item = new SolutionComponentItem
        {
            Name = process.Name,
            DisplayName = process.Name,
            ComponentType = ProcessType,
            ComponentTypeName = ComponentTypes.GetName(ProcessType),
            ObjectId = process.Id,
            ProcessCategory = process.Category,
            WorkflowIdUnique = process.WorkflowIdUnique
        }
    };

    private static OwnerDependent ReferenceDependent(ConnectionReferenceInfo reference, string why, string? state, bool isStateBad) => new()
    {
        Kind = "Connection reference",
        Name = reference.Label,
        Why = why,
        Id = reference.Id,
        Order = ReferenceOrder,
        State = state,
        IsStateBad = isStateBad,
        Item = new SolutionComponentItem
        {
            Name = reference.LogicalName,
            DisplayName = reference.Label,
            ComponentType = ConnectionReferenceType,
            ComponentTypeName = ComponentTypes.GetName(ConnectionReferenceType),
            ComponentLogicalName = "connectionreference",
            ObjectId = reference.Id
        }
    };

    private static SolutionComponentItem Item(Guid id, int componentType, string name) => new()
    {
        Name = name,
        DisplayName = name,
        ComponentType = componentType,
        ComponentTypeName = ComponentTypes.GetName(componentType),
        ObjectId = id
    };

    /// <summary>Reads one kind; a failure is kept as a row saying why, and cancellation ends the lot.</summary>
    private static async Task Read(Found found, string kind, int order, Func<Task> read)
    {
        try
        {
            await read().ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            found.Add(new OwnerDependent { Kind = kind, Name = "Could not check", Why = ex.Message, Error = ex.Message, Order = order });
        }
    }

    /// <summary>
    /// What has been found so far, from several reads at once. One object found twice - a flow
    /// they own that also uses their connection - becomes one row with both reasons.
    /// </summary>
    private sealed class Found
    {
        private readonly List<OwnerDependent> _items = new();

        public void Add(OwnerDependent item)
        {
            lock (_items) _items.Add(item);
        }

        public List<OwnerDependent> Merged()
        {
            var merged = _items
                .GroupBy(i => i.Failed || i.Id == Guid.Empty ? (object)i : (i.Kind, i.Id))
                .Select(g => g.Count() == 1 ? g.First() : Combine(g.ToList()));

            return merged
                .OrderBy(i => i.Failed ? 1 : 0)
                .ThenBy(i => i.Order)
                .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        private static OwnerDependent Combine(List<OwnerDependent> same)
        {
            var first = same[0];
            return new OwnerDependent
            {
                Kind = first.Kind,
                Name = first.Name,
                // Owned first, then the rest.
                Why = string.Join("; ", same.Select(s => s.Why).Distinct().OrderBy(w => w == OwnedByThem ? 0 : 1)),
                // A connection's status says more than whether a reference they own has one.
                State = same.OrderBy(s => s.Why == OwnedByThem ? 1 : 0).Select(s => s.State).FirstOrDefault(s => s is not null),
                IsStateBad = same.Exists(s => s.IsStateBad),
                Item = first.Item,
                Id = first.Id,
                Order = same.Min(s => s.Order)
            };
        }
    }
}
