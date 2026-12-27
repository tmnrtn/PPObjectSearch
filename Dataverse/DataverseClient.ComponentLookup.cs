using PPObjectSearch.Models;

namespace PPObjectSearch.Dataverse;

/// <summary>
/// Components found by id anywhere in the environment, through the default solution - which holds
/// every component - so something outside the solution on screen still gets its name.
/// </summary>
public sealed partial class DataverseClient
{
    private Guid? _defaultSolutionId;

    /// <summary>The default solution's id, read once per client; null where it cannot be found.</summary>
    internal async Task<Guid?> GetDefaultSolutionIdAsync(CancellationToken ct = default)
    {
        if (_defaultSolutionId is { } known) return known;

        using var solution = await GetOneAsync("solutions?$select=solutionid&$filter=uniquename eq 'Default'", ct).ConfigureAwait(false);
        var id = solution.RootElement.TryGetProperty(ValueProperty, out var found) && found.GetArrayLength() > 0 &&
                 Guid.TryParse(JsonHelper.GetString(found[0], "solutionid"), out var parsed)
            ? parsed
            : (Guid?)null;

        _defaultSolutionId = id;
        return id;
    }

    /// <summary>
    /// These components as the solution list reads them - name, display name, type and table - from
    /// the default solution's component summaries. One type at a time, fifteen ids to a request;
    /// a component the summaries do not list is left out, as is any row that was not asked for.
    /// </summary>
    public async Task<IReadOnlyList<SolutionComponentItem>> FindComponentsAsync(
        IEnumerable<(Guid ObjectId, int ComponentType)> components, CancellationToken ct = default)
    {
        var wanted = components.Distinct().ToList();
        if (wanted.Count == 0 || await GetDefaultSolutionIdAsync(ct).ConfigureAwait(false) is not { } defaultId) return [];

        var found = new List<SolutionComponentItem>();

        foreach (var type in wanted.GroupBy(c => c.ComponentType))
        {
            foreach (var chunk in type.Select(c => c.ObjectId).Chunk(15))
            {
                var filter = $"(msdyn_solutionid eq {defaultId}) and (msdyn_componenttype eq {type.Key}) and (" +
                             string.Join(" or ", chunk.Select(id => $"msdyn_objectid eq '{id}'")) + ")";

                found.AddRange(await ReadRowsAsync(
                    EnvironmentUrl + ApiPath + "msdyn_solutioncomponentsummaries?$filter=" + Uri.EscapeDataString(filter),
                    ReadComponent, ct).ConfigureAwait(false));
            }
        }

        // Applied again here, as for recent changes, in case the virtual table ignored the filter.
        var asked = wanted.ToHashSet();
        return found.Where(c => asked.Contains((c.ObjectId, c.ComponentType))).DistinctBy(c => (c.ObjectId, c.ComponentType)).ToList();
    }
}
