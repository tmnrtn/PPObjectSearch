using System.Text;
using System.Text.Json;
using PPObjectSearch.Models;

namespace PPObjectSearch.Dataverse;

/// <summary>The table behind a Table component, as its child-component queries need it.</summary>
public sealed record TableIdentity(Guid MetadataId, string LogicalName, int? ObjectTypeCode, string? DisplayName);

/// <summary>
/// Reads what a table owns - columns, relationships, keys, forms, views, charts and dashboards -
/// the same grouping the maker portal's table page shows.
///
/// Each kind is listed with only the handful of properties its row needs. The full record waits
/// until a child is selected: a form or view carries its entire XML definition, and a column's
/// real properties only exist on its concrete metadata type, which the list does not know until
/// it has read the row.
/// </summary>
public sealed partial class DataverseClient
{
    /// <summary>
    /// Resolves a Table component to its table. A table component's object id is the table's
    /// metadata id, so that is tried first; the logical name is the fallback for an environment
    /// where the two have come apart.
    /// </summary>
    public async Task<TableIdentity?> GetTableIdentityAsync(
        Guid metadataId,
        string? logicalNameHint,
        CancellationToken ct = default)
    {
        const string select = "?$select=MetadataId,LogicalName,SchemaName,ObjectTypeCode,DisplayName";

        var keys = new List<string>();
        if (metadataId != Guid.Empty) keys.Add($"EntityDefinitions({metadataId})");
        if (!string.IsNullOrWhiteSpace(logicalNameHint))
        {
            keys.Add($"EntityDefinitions(LogicalName='{Uri.EscapeDataString(logicalNameHint.ToLowerInvariant())}')");
        }

        for (var i = 0; i < keys.Count; i++)
        {
            try
            {
                using var doc = await GetJsonAsync(EnvironmentUrl + ApiPath + keys[i] + select, ct)
                    .ConfigureAwait(false);

                var row = doc.RootElement;
                var logicalName = JsonHelper.GetString(row, "LogicalName");
                if (string.IsNullOrWhiteSpace(logicalName)) continue;

                var id = MetadataIdOf(row);

                return new TableIdentity(
                    id == Guid.Empty ? metadataId : id,
                    logicalName,
                    JsonHelper.GetInt(row, "ObjectTypeCode"),
                    ReadLabel(row, "DisplayName"));
            }
            catch (DataverseException) when (i + 1 < keys.Count)
            {
                // Try the next way of naming the table before giving up on it.
            }
        }

        return null;
    }

    /// <summary>Every column on the table, system ones included - hiding them would be a lie.</summary>
    public async Task<IReadOnlyList<TableChild>> GetTableColumnsAsync(
        TableIdentity table,
        CancellationToken ct = default)
    {
        var url = EnvironmentUrl + ApiPath + $"EntityDefinitions({table.MetadataId})/Attributes" +
                  "?$select=MetadataId,LogicalName,SchemaName,DisplayName,AttributeType," +
                  "RequiredLevel,IsManaged,IsPrimaryId,IsPrimaryName";

        return await ReadListAsync(url, row =>
        {
            var logicalName = JsonHelper.GetString(row, "LogicalName");
            if (string.IsNullOrWhiteSpace(logicalName)) return null;

            var id = MetadataIdOf(row);

            var detail = JsonHelper.GetString(row, "AttributeType");

            detail = ReadNested(row, "RequiredLevel", "Value") switch
            {
                "ApplicationRequired" => Join(detail, "required"),
                "SystemRequired" => Join(detail, "system required"),
                "Recommended" => Join(detail, "recommended"),
                _ => detail
            };

            if (JsonHelper.GetBool(row, "IsPrimaryId") ?? false) detail = Join(detail, "primary id");
            if (JsonHelper.GetBool(row, "IsPrimaryName") ?? false) detail = Join(detail, "primary name");

            return new TableChild
            {
                Kind = TableChildKind.Column,
                Name = logicalName,
                DisplayName = ReadLabel(row, "DisplayName"),
                Detail = detail,
                IsManaged = JsonHelper.GetBool(row, "IsManaged") ?? false,
                Id = id,
                // Only the concrete metadata type carries a column's real properties - maximum
                // length, precision, the choice's own options - so the list's @odata.type picks
                // the cast. GetChildPropertiesAsync drops back to the base type if it is refused.
                PropertiesQuery = BuildColumnQuery(table.MetadataId, id, JsonHelper.GetString(row, "@odata.type"))
            };
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Relationships in all three shapes. A table sits on the parent end of its one-to-many
    /// relationships and the child end of its many-to-one ones, so both are listed from this
    /// table's point of view rather than the metadata's.
    /// </summary>
    public async Task<IReadOnlyList<TableChild>> GetTableRelationshipsAsync(
        TableIdentity table,
        CancellationToken ct = default)
    {
        const string oneToManySelect =
            "?$select=MetadataId,SchemaName,ReferencedEntity,ReferencingEntity,IsManaged";

        const string manyToManySelect =
            "?$select=MetadataId,SchemaName,Entity1LogicalName,Entity2LogicalName,IsManaged";

        var results = new List<TableChild>();

        var root = EnvironmentUrl + ApiPath + $"EntityDefinitions({table.MetadataId})/";

        results.AddRange(await ReadListAsync(root + "OneToManyRelationships" + oneToManySelect,
            row => ReadRelationship(row, "1:N", JsonHelper.GetString(row, "ReferencingEntity"),
                "OneToManyRelationshipMetadata"), ct).ConfigureAwait(false));

        results.AddRange(await ReadListAsync(root + "ManyToOneRelationships" + oneToManySelect,
            row => ReadRelationship(row, "N:1", JsonHelper.GetString(row, "ReferencedEntity"),
                "OneToManyRelationshipMetadata"), ct).ConfigureAwait(false));

        results.AddRange(await ReadListAsync(root + "ManyToManyRelationships" + manyToManySelect,
            row =>
            {
                // Which of the two ends is "the other table" depends on which end this table is.
                var first = JsonHelper.GetString(row, "Entity1LogicalName");
                var second = JsonHelper.GetString(row, "Entity2LogicalName");
                var other = string.Equals(first, table.LogicalName, StringComparison.OrdinalIgnoreCase)
                    ? second
                    : first;

                return ReadRelationship(row, "N:N", other, "ManyToManyRelationshipMetadata");
            }, ct).ConfigureAwait(false));

        return results;
    }

    /// <summary>Alternate keys.</summary>
    public async Task<IReadOnlyList<TableChild>> GetTableKeysAsync(
        TableIdentity table,
        CancellationToken ct = default)
    {
        var url = EnvironmentUrl + ApiPath + $"EntityDefinitions({table.MetadataId})/Keys" +
                  "?$select=MetadataId,LogicalName,SchemaName,DisplayName,KeyAttributes,EntityKeyIndexStatus,IsManaged";

        return await ReadListAsync(url, row =>
        {
            var logicalName = JsonHelper.GetString(row, "LogicalName") ?? JsonHelper.GetString(row, "SchemaName");
            if (string.IsNullOrWhiteSpace(logicalName)) return null;

            var id = MetadataIdOf(row);

            var columns = row.TryGetProperty("KeyAttributes", out var attributes) &&
                          attributes.ValueKind == JsonValueKind.Array
                ? string.Join(", ", attributes.EnumerateArray().Select(a => a.GetString()).Where(a => a is not null))
                : null;

            return new TableChild
            {
                Kind = TableChildKind.Key,
                Name = logicalName,
                DisplayName = ReadLabel(row, "DisplayName"),
                Detail = string.IsNullOrWhiteSpace(columns) ? JsonHelper.GetString(row, "EntityKeyIndexStatus") : columns,
                IsManaged = JsonHelper.GetBool(row, "IsManaged") ?? false,
                Id = id,
                PropertiesQuery = $"EntityDefinitions({table.MetadataId})/Keys({id})"
            };
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Forms and table dashboards, which are the same systemform rows - type 0 is a dashboard,
    /// everything else is a form - so one query answers both.
    /// </summary>
    public async Task<IReadOnlyList<TableChild>> GetTableFormsAsync(
        TableIdentity table,
        CancellationToken ct = default)
    {
        const string select = "systemforms?$select=formid,name,type,ismanaged&$filter=";

        return await ReadRecordListAsync(select, "objecttypecode", table, row =>
        {
            if (!Guid.TryParse(JsonHelper.GetString(row, "formid"), out var id)) return null;

            var type = JsonHelper.GetInt(row, "type");

            return new TableChild
            {
                Kind = type == 0 ? TableChildKind.Dashboard : TableChildKind.Form,
                Name = JsonHelper.GetString(row, "name") ?? id.ToString(),
                Detail = JsonHelper.GetString(row, "type@OData.Community.Display.V1.FormattedValue"),
                IsManaged = JsonHelper.GetBool(row, "ismanaged") ?? false,
                Id = id,
                PropertiesQuery = $"systemforms({id})"
            };
        }, ct).ConfigureAwait(false);
    }

    /// <summary>System views. Personal views belong to their owner, not to the table's solution.</summary>
    public async Task<IReadOnlyList<TableChild>> GetTableViewsAsync(
        TableIdentity table,
        CancellationToken ct = default)
    {
        const string select = "savedqueries?$select=savedqueryid,name,querytype,isdefault,ismanaged&$filter=";

        return await ReadRecordListAsync(select, "returnedtypecode", table, row =>
        {
            if (!Guid.TryParse(JsonHelper.GetString(row, "savedqueryid"), out var id)) return null;

            var queryType = JsonHelper.GetString(row, "querytype@OData.Community.Display.V1.FormattedValue");
            var isDefault = JsonHelper.GetBool(row, "isdefault") ?? false;

            return new TableChild
            {
                Kind = TableChildKind.View,
                Name = JsonHelper.GetString(row, "name") ?? id.ToString(),
                Detail = isDefault ? Join(queryType, "default") : queryType,
                IsManaged = JsonHelper.GetBool(row, "ismanaged") ?? false,
                Id = id,
                PropertiesQuery = $"savedqueries({id})"
            };
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Charts owned by the table.</summary>
    public async Task<IReadOnlyList<TableChild>> GetTableChartsAsync(
        TableIdentity table,
        CancellationToken ct = default)
    {
        const string select = "savedqueryvisualizations?$select=savedqueryvisualizationid,name,isdefault," +
                              "ismanaged&$filter=";

        return await ReadRecordListAsync(select, "primaryentitytypecode", table, row =>
        {
            if (!Guid.TryParse(JsonHelper.GetString(row, "savedqueryvisualizationid"), out var id)) return null;

            return new TableChild
            {
                Kind = TableChildKind.Chart,
                Name = JsonHelper.GetString(row, "name") ?? id.ToString(),
                Detail = (JsonHelper.GetBool(row, "isdefault") ?? false) ? "default" : null,
                IsManaged = JsonHelper.GetBool(row, "ismanaged") ?? false,
                Id = id,
                PropertiesQuery = $"savedqueryvisualizations({id})"
            };
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Every property of one child, read from its own record, and a choice column's options. A
    /// column's query names a concrete metadata type it may turn out not to have, so the cast and
    /// its expansion are dropped in turn rather than failing - the base type still answers most of
    /// the question.
    /// </summary>
    public async Task<ChildDetails> GetChildDetailsAsync(
        TableChild child,
        CancellationToken ct = default)
    {
        var queries = Fallbacks(child.PropertiesQuery);

        for (var i = 0; i < queries.Count; i++)
        {
            try
            {
                // Metadata endpoints ignore the annotation preference; record endpoints use it to
                // return option labels and lookup names alongside the raw values.
                using var doc = await GetJsonAsync(EnvironmentUrl + ApiPath + queries[i], ct, Annotations.Formatted)
                    .ConfigureAwait(false);

                var properties = RecordProperties.Flatten(doc.RootElement);
                var options = ChoiceOptionReader.Read(doc.RootElement);

                if (child.Kind == TableChildKind.Column)
                {
                    options = await AddStateDetailsAsync(child.PropertiesQuery, options, ct).ConfigureAwait(false);
                }

                return new ChildDetails(properties, options);
            }
            catch (DataverseException) when (i + 1 < queries.Count)
            {
                // Fall back to the less specific query.
            }
        }

        return ChildDetails.Empty;
    }

    /// <summary>
    /// A status option only carries the number of its state, and a state option the number of its
    /// default status - which says little until both ends are named. The table's other column of
    /// the pair is read for its labels; if it cannot be, the numbers are still shown.
    /// </summary>
    private async Task<IReadOnlyList<ChoiceOption>> AddStateDetailsAsync(
        string propertiesQuery,
        IReadOnlyList<ChoiceOption> options,
        CancellationToken ct)
    {
        var statuses = ChoiceOptionList.AreStatuses(options);
        if (!statuses && !ChoiceOptionList.AreStates(options)) return options;

        var attributes = propertiesQuery.IndexOf("/Attributes(", StringComparison.Ordinal);
        if (attributes < 0) return options;

        var type = statuses ? "StateAttributeMetadata" : "StatusAttributeMetadata";
        var url = EnvironmentUrl + ApiPath + propertiesQuery[..attributes] +
                  $"/Attributes/Microsoft.Dynamics.CRM.{type}?$select=LogicalName&$expand=OptionSet";

        IReadOnlyList<ChoiceOption> pair;

        try
        {
            using var doc = await GetJsonAsync(url, ct).ConfigureAwait(false);

            pair = doc.RootElement.TryGetProperty("value", out var rows) && rows.ValueKind == JsonValueKind.Array
                ? rows.EnumerateArray().Select(ChoiceOptionReader.Read).FirstOrDefault(o => o.Count > 0) ?? []
                : [];
        }
        catch (DataverseException)
        {
            return options;
        }

        return statuses
            ? ChoiceOptionReader.WithStateLabels(options, pair)
            : ChoiceOptionReader.WithStatuses(options, pair);
    }

    /// <summary>The same query with its expansion, then its type cast, taken off.</summary>
    private static List<string> Fallbacks(string query)
    {
        var queries = new List<string> { query };

        var options = query.IndexOf('?');
        if (options > 0) queries.Add(query[..options]);

        var cast = queries[^1].IndexOf("/Microsoft.Dynamics.CRM.", StringComparison.Ordinal);
        if (cast > 0) queries.Add(queries[^1][..cast]);

        return queries;
    }

    private static string BuildColumnQuery(Guid tableId, Guid columnId, string? odataType)
    {
        var query = $"EntityDefinitions({tableId})/Attributes({columnId})";

        // "#Microsoft.Dynamics.CRM.StringAttributeMetadata" -> a cast segment.
        var type = odataType?.TrimStart('#');
        if (string.IsNullOrWhiteSpace(type) || !type.StartsWith("Microsoft.Dynamics.CRM.", StringComparison.Ordinal))
        {
            return query;
        }

        query += "/" + type;

        // A choice column's options are the point of looking at it, and they only arrive expanded.
        return type.Contains("Picklist", StringComparison.Ordinal) ||
               type.Contains("State", StringComparison.Ordinal) ||
               type.Contains("Status", StringComparison.Ordinal) ||
               type.Contains("Boolean", StringComparison.Ordinal)
            ? query + "?$expand=OptionSet"
            : query;
    }

    private static TableChild? ReadRelationship(JsonElement row, string shape, string? otherEntity, string metadataType)
    {
        var schemaName = JsonHelper.GetString(row, "SchemaName");
        if (string.IsNullOrWhiteSpace(schemaName)) return null;

        var id = MetadataIdOf(row);

        return new TableChild
        {
            Kind = TableChildKind.Relationship,
            Name = schemaName,
            Detail = string.IsNullOrWhiteSpace(otherEntity) ? shape : $"{shape}  {otherEntity}",
            IsManaged = JsonHelper.GetBool(row, "IsManaged") ?? false,
            Id = id,
            PropertiesQuery = $"RelationshipDefinitions({id})/Microsoft.Dynamics.CRM.{metadataType}"
        };
    }

    /// <summary>
    /// Reads a table-owned record type. The entity name columns these tables filter on are
    /// strings in the Web API, but the underlying columns are object type codes, so a rejected
    /// string filter is retried numerically rather than losing the whole section.
    /// </summary>
    private async Task<IReadOnlyList<TableChild>> ReadRecordListAsync(
        string selectClause,
        string typeColumn,
        TableIdentity table,
        Func<JsonElement, TableChild?> read,
        CancellationToken ct)
    {
        var url = EnvironmentUrl + ApiPath + selectClause + $"{typeColumn} eq '{table.LogicalName}'";

        try
        {
            return await ReadListAsync(url, read, ct, Annotations.Formatted).ConfigureAwait(false);
        }
        catch (DataverseException) when (table.ObjectTypeCode is not null)
        {
            var byCode = EnvironmentUrl + ApiPath + selectClause + $"{typeColumn} eq {table.ObjectTypeCode}";
            return await ReadListAsync(byCode, read, ct, Annotations.Formatted).ConfigureAwait(false);
        }
    }

    private async Task<IReadOnlyList<TableChild>> ReadListAsync(
        string url,
        Func<JsonElement, TableChild?> read,
        CancellationToken ct,
        string? annotations = null)
    {
        var results = new List<TableChild>();

        await ForEachRowAsync(url, annotations, row =>
        {
            var child = read(row);
            if (child is null) return;

            child.BuildFilterIndex();
            results.Add(child);
        }, ct).ConfigureAwait(false);

        return results;
    }

    /// <summary>A metadata row's own id; empty when it has none.</summary>
    private static Guid MetadataIdOf(JsonElement row) =>
        Guid.TryParse(JsonHelper.GetString(row, "MetadataId"), out var id) ? id : Guid.Empty;

    /// <summary>The user-facing text of a metadata Label, whichever shape it arrives in.</summary>
    private static string? ReadLabel(JsonElement row, string property)
    {
        if (!row.TryGetProperty(property, out var label)) return null;

        var text = RecordProperties.LabelText(label);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static string? ReadNested(JsonElement row, string property, string child) =>
        row.TryGetProperty(property, out var nested) && nested.ValueKind == JsonValueKind.Object
            ? JsonHelper.GetString(nested, child)
            : null;

    private static string? Join(string? first, string second) =>
        string.IsNullOrWhiteSpace(first) ? second : $"{first}, {second}";
}

/// <summary>
/// Reads a choice column's options out of its expanded option set, one <see cref="ChoiceOption"/>
/// per option - the same facts <see cref="RecordProperties"/> packs onto one line, kept apart so
/// they can be shown and copied as a table.
/// </summary>
internal static partial class ChoiceOptionReader
{
    public static IReadOnlyList<ChoiceOption> Read(JsonElement column)
    {
        if (column.ValueKind != JsonValueKind.Object ||
            !column.TryGetProperty("OptionSet", out var set) ||
            set.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var options = new List<ChoiceOption>();

        if (set.TryGetProperty("Options", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            options.AddRange(list.EnumerateArray().Select(ReadOption).OfType<ChoiceOption>());
        }

        // A yes/no column's option set has its two options by name instead of in a list.
        if (options.Count == 0)
        {
            foreach (var name in new[] { "FalseOption", "TrueOption" })
            {
                if (set.TryGetProperty(name, out var single) && ReadOption(single) is { } option) options.Add(option);
            }
        }

        // A status column reads best grouped by the state each status belongs to. The sort is
        // stable, so the order within a state stays the one the option set gives.
        return ChoiceOptionList.AreStatuses(options)
            ? options.OrderBy(o => o.State ?? int.MaxValue).ToList()
            : options;
    }

    private static ChoiceOption? ReadOption(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        if (!element.TryGetProperty("Value", out var raw) || !raw.TryGetInt32(out var value)) return null;

        var label = element.TryGetProperty("Label", out var l) ? RecordProperties.LabelText(l) : null;
        var description = element.TryGetProperty("Description", out var d) ? RecordProperties.LabelText(d) : null;
        var color = JsonHelper.GetString(element, "Color");

        return new ChoiceOption
        {
            Value = value,
            Label = string.IsNullOrWhiteSpace(label) ? "(unlabelled)" : label,
            Description = string.IsNullOrWhiteSpace(description) ? null : description,
            Color = color is not null && HexColour().IsMatch(color) ? color : null,
            State = JsonHelper.GetInt(element, "State"),
            DefaultStatus = JsonHelper.GetInt(element, "DefaultStatus")
        };
    }

    /// <summary>Names each status option's state, and marks the status a state defaults to.</summary>
    public static IReadOnlyList<ChoiceOption> WithStateLabels(IReadOnlyList<ChoiceOption> statuses, IReadOnlyList<ChoiceOption> states)
    {
        var byValue = states.GroupBy(s => s.Value).ToDictionary(g => g.Key, g => g.First());

        return statuses.Select(status =>
        {
            if (status.State is not { } state || !byValue.TryGetValue(state, out var owner)) return status;

            return status with { StateLabel = owner.Label, IsDefaultForState = owner.DefaultStatus == status.Value };
        }).ToList();
    }

    /// <summary>Lists, against each state option, the status options that belong to it.</summary>
    public static IReadOnlyList<ChoiceOption> WithStatuses(IReadOnlyList<ChoiceOption> states, IReadOnlyList<ChoiceOption> statuses) =>
        states.Select(state => state with
        {
            Statuses = string.Join(", ", statuses.Where(s => s.State == state.Value).Select(s => $"{s.Label} ({s.Value})"))
        }).ToList();

    [System.Text.RegularExpressions.GeneratedRegex("^#([0-9A-Fa-f]{3}|[0-9A-Fa-f]{6})$")]
    private static partial System.Text.RegularExpressions.Regex HexColour();
}

/// <summary>
/// Turns one Dataverse record into readable property rows. Nested objects become dotted paths and
/// arrays indexed ones, so a choice's options and a key's column list stay visible instead of
/// collapsing into "[object]".
/// </summary>
internal static class RecordProperties
{
    private const string FormattedSuffix = "@OData.Community.Display.V1.FormattedValue";
    private const int MaxDepth = 8;

    public static IReadOnlyList<ComponentProperty> Flatten(JsonElement element)
    {
        var rows = new List<ComponentProperty>();
        Flatten(element, null, rows, 0);
        return rows;
    }

    private static void Flatten(JsonElement element, string? path, List<ComponentProperty> rows, int depth)
    {
        if (depth > MaxDepth) return;

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                FlattenObject(element, path, rows, depth);
                break;

            case JsonValueKind.Array:
                FlattenArray(element, path, rows, depth);
                break;

            default:
                Add(rows, path, Scalar(element));
                break;
        }
    }

    private static void FlattenObject(JsonElement element, string? path, List<ComponentProperty> rows, int depth)
    {
        // A wrapper carrying one fact is that fact, not a branch of the tree.
        if (TryCollapse(element, out var collapsed))
        {
            Add(rows, path, collapsed);
            return;
        }

        foreach (var property in element.EnumerateObject())
        {
            // @odata.context and friends describe the response, not the component; the
            // formatted-value annotations are folded into their own property below.
            if (property.Name.Contains('@', StringComparison.Ordinal)) continue;

            var name = Combine(path, CleanName(property.Name));

            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
            {
                Flatten(property.Value, name, rows, depth + 1);
                continue;
            }

            var formatted = element.TryGetProperty(property.Name + FormattedSuffix, out var annotation)
                ? annotation.GetString()
                : null;

            Add(rows, name, Merge(formatted, Scalar(property.Value)));
        }
    }

    private static void FlattenArray(JsonElement element, string? path, List<ComponentProperty> rows, int depth)
    {
        var items = element.EnumerateArray().ToList();

        // A list of plain values reads better on one line than as ten indexed rows.
        if (items.Count > 0 && items.TrueForAll(i => i.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array)))
        {
            Add(rows, path, string.Join(", ", items.Select(Scalar).Where(v => v is not null)));
            return;
        }

        for (var i = 0; i < items.Count; i++)
        {
            Flatten(items[i], ItemPath(path, i), rows, depth + 1);
        }
    }

    /// <summary>
    /// Dataverse metadata wraps single facts in objects: a label in its localizations, a settable
    /// flag in its managed-property machinery, a choice option in its label, colour and state.
    /// Left alone each of those spreads one answer over a dozen rows and buries the ones that
    /// matter, so they collapse back to the line a reader is actually after. An empty result
    /// still counts as collapsed - <see cref="Add"/> drops it, which is the point.
    /// </summary>
    private static bool TryCollapse(JsonElement element, out string? value)
    {
        value = OptionText(element) ?? LabelText(element) ?? ManagedPropertyText(element);
        return value is not null;
    }

    /// <summary>
    /// One choice option on the single line it reads as - "Active  (1)" - because its value and
    /// its label are only useful together. A state or status option also carries the statecode it
    /// belongs to or the status it defaults to, which is what such a column is opened to check.
    /// </summary>
    private static string? OptionText(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;
        if (!element.TryGetProperty("Value", out var raw) || raw.ValueKind != JsonValueKind.Number) return null;
        if (!element.TryGetProperty("Label", out var label)) return null;

        var text = LabelText(label);
        if (text is null) return null;

        var line = new StringBuilder(string.IsNullOrWhiteSpace(text) ? "(unlabelled)" : text)
            .Append("  (").Append(Scalar(raw)).Append(')');

        if (JsonHelper.GetInt(element, "State") is { } state) line.Append("  state ").Append(state);

        if (JsonHelper.GetInt(element, "DefaultStatus") is { } status)
        {
            line.Append("  default status ").Append(status);
        }

        var colour = JsonHelper.GetString(element, "Color");
        if (!string.IsNullOrWhiteSpace(colour)) line.Append("  ").Append(colour);

        var description = element.TryGetProperty("Description", out var d) ? LabelText(d) : null;
        if (!string.IsNullOrWhiteSpace(description)) line.Append("  - ").Append(description);

        return line.ToString();
    }

    /// <summary>
    /// The text of a metadata Label - the user's own language where there is one, otherwise the
    /// first localization carrying any text. Null for anything that is not a Label, and an empty
    /// string for a Label that has never been given text.
    /// </summary>
    internal static string? LabelText(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;

        var isLabel = false;

        if (element.TryGetProperty("UserLocalizedLabel", out var user))
        {
            isLabel = true;

            var text = JsonHelper.GetString(user, "Label");
            if (!string.IsNullOrWhiteSpace(text)) return text;
        }

        if (element.TryGetProperty("LocalizedLabels", out var localized))
        {
            isLabel = true;

            if (localized.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in localized.EnumerateArray())
                {
                    var text = JsonHelper.GetString(entry, "Label");
                    if (!string.IsNullOrWhiteSpace(text)) return text;
                }
            }
        }

        return isLabel ? string.Empty : null;
    }

    /// <summary>
    /// A BooleanManagedProperty and its relatives - RequiredLevel, AttributeTypeName, every
    /// IsValidFor flag - are a value plus the machinery saying who may change it. The value is
    /// the property; the machinery is the same two rows on every one of them.
    /// </summary>
    private static string? ManagedPropertyText(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return null;

        string? value = null;

        foreach (var property in element.EnumerateObject())
        {
            switch (property.Name)
            {
                case "Value" when property.Value.ValueKind is not (JsonValueKind.Object or JsonValueKind.Array):
                    value = Scalar(property.Value);
                    break;

                case "CanBeChanged":
                case "ManagedPropertyLogicalName":
                    break;

                default:
                    return null;
            }
        }

        return value;
    }

    /// <summary>
    /// "OptionSet.Options[3]" says less than "OptionSet.Option 4" - a choice's options read as a
    /// numbered list, not as array subscripts. A path not named as a plural keeps its index.
    /// </summary>
    private static string ItemPath(string? path, int index)
    {
        if (string.IsNullOrEmpty(path)) return $"[{index}]";

        var dot = path.LastIndexOf('.');
        var last = dot >= 0 ? path[(dot + 1)..] : path;

        return last.Length > 1 && last.EndsWith('s') && !last.EndsWith("ss", StringComparison.Ordinal)
            ? $"{path[..^1]} {index + 1}"
            : $"{path}[{index}]";
    }

    private static void Add(List<ComponentProperty> rows, string? name, string? value)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(value)) return;

        rows.Add(new ComponentProperty { Name = name, Value = value });
    }

    private static string Combine(string? path, string name) =>
        string.IsNullOrEmpty(path) ? name : path + "." + name;

    /// <summary>Lookups arrive as _ownerid_value; the underscores are plumbing, not a name.</summary>
    private static string CleanName(string name) =>
        name.Length > 7 && name.StartsWith('_') && name.EndsWith("_value", StringComparison.Ordinal)
            ? name[1..^6]
            : name;

    /// <summary>
    /// The label Dataverse formats an option or lookup into, keeping the raw value alongside it -
    /// the code behind a status and the id behind a lookup are both worth seeing.
    /// </summary>
    private static string? Merge(string? formatted, string? raw)
    {
        if (string.IsNullOrWhiteSpace(formatted)) return raw;
        if (string.IsNullOrWhiteSpace(raw) || string.Equals(formatted, raw, StringComparison.Ordinal)) return formatted;

        return new StringBuilder(formatted).Append("  (").Append(raw).Append(')').ToString();
    }

    private static string? Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString(),
        JsonValueKind.Number => value.ToString(),
        JsonValueKind.True => "True",
        JsonValueKind.False => "False",
        _ => null
    };
}
