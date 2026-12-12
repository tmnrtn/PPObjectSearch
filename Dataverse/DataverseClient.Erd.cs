using System.Text.Json;
using PPObjectSearch.Models;

namespace PPObjectSearch.Dataverse;

public sealed partial class DataverseClient
{
    /// <summary>
    /// A table's columns and the relationships it starts, for an entity relationship diagram: its
    /// lookups (many-to-one, so a one-to-many is read from its many end) and its many-to-many
    /// relationships. Null when the table cannot be found by metadata id or logical name.
    /// </summary>
    public async Task<ErdTable?> GetErdTableAsync(Guid metadataId, string? logicalNameHint, CancellationToken ct = default)
    {
        const string select = "?$select=MetadataId,LogicalName,DisplayName,IsCustomEntity,IsIntersect,PrimaryIdAttribute";

        var keys = new List<string>();
        if (metadataId != Guid.Empty) keys.Add($"EntityDefinitions({metadataId})");
        if (!string.IsNullOrWhiteSpace(logicalNameHint))
        {
            keys.Add($"EntityDefinitions(LogicalName='{Uri.EscapeDataString(logicalNameHint.ToLowerInvariant())}')");
        }

        for (var i = 0; i < keys.Count; i++)
        {
            ErdHeader header;
            try
            {
                header = await ReadErdHeaderAsync(EnvironmentUrl + ApiPath + keys[i] + select, ct).ConfigureAwait(false);
            }
            catch (DataverseException) when (i + 1 < keys.Count)
            {
                // Try the next way of naming the table before giving up on it.
                continue;
            }

            if (string.IsNullOrWhiteSpace(header.LogicalName)) continue;

            // The key that answered names the table for the rest.
            var root = EnvironmentUrl + ApiPath + keys[i] + "/";

            var columns = await ReadErdColumnsAsync(root, header.PrimaryId, ct).ConfigureAwait(false);
            var lookups = await ReadErdLookupsAsync(root, ct).ConfigureAwait(false);
            var manyToMany = await ReadErdManyToManyAsync(root, ct).ConfigureAwait(false);

            return new ErdTable(header.LogicalName, header.DisplayName, columns, lookups, manyToMany, header.IsCustom, header.IsIntersect);
        }

        return null;
    }

    /// <summary>What the table's own definition says about it.</summary>
    private sealed record ErdHeader(string? LogicalName, string? DisplayName, bool IsCustom, bool IsIntersect, string? PrimaryId);

    private async Task<ErdHeader> ReadErdHeaderAsync(string url, CancellationToken ct)
    {
        using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);
        var row = doc.RootElement;
        return new ErdHeader(
            JsonHelper.GetString(row, "LogicalName"),
            ReadLabel(row, "DisplayName"),
            JsonHelper.GetBool(row, "IsCustomEntity") ?? false,
            JsonHelper.GetBool(row, "IsIntersect") ?? false,
            JsonHelper.GetString(row, "PrimaryIdAttribute"));
    }

    /// <summary>The table's own columns, under <paramref name="root"/> - the key that answered.</summary>
    private async Task<List<ErdColumn>> ReadErdColumnsAsync(string root, string? primaryId, CancellationToken ct)
    {
        var columns = new List<ErdColumn>();
        await ForEachRowAsync(root + "Attributes?$select=LogicalName,DisplayName,AttributeType,AttributeTypeName," +
                              "RequiredLevel,IsPrimaryId,IsPrimaryName,IsCustomAttribute,AttributeOf", null, a =>
        {
            // A column with AttributeOf is another's shadow - a lookup's name, a choice's label.
            if (JsonHelper.GetString(a, "AttributeOf") is { Length: > 0 }) return;
            if (JsonHelper.GetString(a, "LogicalName") is not { Length: > 0 } name) return;

            // An account's address ids say they are primary ids too; the table names its own.
            columns.Add(new ErdColumn(
                name,
                ReadLabel(a, "DisplayName"),
                ColumnType(a),
                primaryId is { Length: > 0 }
                    ? string.Equals(name, primaryId, StringComparison.OrdinalIgnoreCase)
                    : JsonHelper.GetBool(a, "IsPrimaryId") ?? false,
                JsonHelper.GetBool(a, "IsPrimaryName") ?? false,
                ReadNested(a, "RequiredLevel", "Value") is "ApplicationRequired" or "SystemRequired",
                JsonHelper.GetBool(a, "IsCustomAttribute") ?? false));
        }, ct).ConfigureAwait(false);
        return columns;
    }

    /// <summary>The table's lookups - its many-to-one relationships.</summary>
    private async Task<List<ErdLookup>> ReadErdLookupsAsync(string root, CancellationToken ct)
    {
        var lookups = new List<ErdLookup>();
        await ForEachRowAsync(root + "ManyToOneRelationships?$select=SchemaName,ReferencedEntity,ReferencingAttribute", null, r =>
        {
            if (JsonHelper.GetString(r, "ReferencingAttribute") is { Length: > 0 } column &&
                JsonHelper.GetString(r, "ReferencedEntity") is { Length: > 0 } target)
            {
                lookups.Add(new ErdLookup(JsonHelper.GetString(r, "SchemaName") ?? column, column, target));
            }
        }, ct).ConfigureAwait(false);
        return lookups;
    }

    /// <summary>The table's many-to-many relationships.</summary>
    private async Task<List<ErdManyToMany>> ReadErdManyToManyAsync(string root, CancellationToken ct)
    {
        var manyToMany = new List<ErdManyToMany>();
        await ForEachRowAsync(root + "ManyToManyRelationships?$select=SchemaName,Entity1LogicalName,Entity2LogicalName,IntersectEntityName,IsCustomRelationship", null, r =>
        {
            if (JsonHelper.GetString(r, "Entity1LogicalName") is { Length: > 0 } first &&
                JsonHelper.GetString(r, "Entity2LogicalName") is { Length: > 0 } second)
            {
                manyToMany.Add(new ErdManyToMany(
                    JsonHelper.GetString(r, "SchemaName") ?? $"{first}_{second}", first, second,
                    JsonHelper.GetString(r, "IntersectEntityName"),
                    JsonHelper.GetBool(r, "IsCustomRelationship") ?? true));
            }
        }, ct).ConfigureAwait(false);
        return manyToMany;
    }

    /// <summary>Every table's display name by logical name - to name the tables a diagram reaches outside its solutions.</summary>
    public async Task<IReadOnlyDictionary<string, string?>> GetTableDisplayNamesAsync(CancellationToken ct = default) =>
        (await TableNamesAsync(ct).ConfigureAwait(false))
            .GroupBy(t => t.LogicalName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First().DisplayName, StringComparer.OrdinalIgnoreCase);

    /// <summary>"String", "Lookup", "MultiSelectPicklist" - the type name without its "Type", else the older attribute type.</summary>
    private static string ColumnType(JsonElement attribute)
    {
        var name = ReadNested(attribute, "AttributeTypeName", "Value");
        if (!string.IsNullOrWhiteSpace(name))
        {
            return name.EndsWith("Type", StringComparison.Ordinal) && name.Length > 4 ? name[..^4] : name;
        }

        return JsonHelper.GetString(attribute, "AttributeType") ?? "Unknown";
    }
}
