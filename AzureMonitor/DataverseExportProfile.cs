using System.Text;
using PPObjectSearch.Models;

namespace PPObjectSearch.AzureMonitor;

/// <summary>A plug-in's executions over a period, from its dependency rows.</summary>
public sealed record PluginTelemetrySummary(long Executions, long Failures, double? AverageMs, double? P95Ms, DateTimeOffset? Last)
{
    public static PluginTelemetrySummary None { get; } = new(0, 0, null, null, null);
}

/// <summary>
/// The Power Platform admin center's Dataverse data export, as written to Application Insights:
/// plug-in executions as <c>dependencies</c>, Web API calls as <c>requests</c>, and what threw as
/// <c>exceptions</c>, tied together by operation id.
///
/// What each table holds follows Microsoft's "Telemetry events for Microsoft Dataverse": a plug-in
/// execution is a dependency of type <c>Plugin</c> named by its fully qualified type, with
/// <c>PluginType</c>, <c>StepName</c> and <c>EntityName</c> among its dimensions; a request is named
/// only "Web API Request" or "Organization Service Request", so <c>operation_Name</c> says what it
/// was; an exception carries <c>exceptionSource</c>, <c>pluginName</c> and <c>entityName</c>.
///
/// No row names its environment - every one is the role "CDS Data Export", and the dimensions hold
/// only the user agent - except a request, whose URL holds the environment's host. A plug-in or an
/// exception is this environment's when a request to it shares its operation: see <see cref="EnvironmentFilter"/>.
/// </summary>
public sealed class DataverseExportProfile : ITelemetryProfile
{
    public static DataverseExportProfile Instance { get; } = new();

    private DataverseExportProfile()
    {
    }

    public TelemetryKind Kind => TelemetryKind.DataverseExport;

    /// <summary>Most rows read per table in one period; past it the result says it is cut short.</summary>
    public const int MaxRows = Dataverse.DataverseClient.MaxFailureRows;

    // Plug-in executions are dependencies of type "Plugin"; SDK calls are "SDK Retrieve" and the like.
    private const string PluginRows = "dependencies\n| where type =~ 'Plugin'\n";

    // Dimension names, matched without case: the dependency's are capitalised, the exception's not.
    private const string PluginTypeKey = "PluginType";
    private const string StepNameKey = "StepName";
    private const string EntityNameKey = "EntityName";
    private const string ExceptionSourceKey = "exceptionSource";

    // Columns read from more than one table's rows.
    private const string OperationIdColumn = "operation_Id";
    private const string CustomDimensionsColumn = "customDimensions";
    private const string ResultCodeColumn = "resultCode";

    // ---------------------------------------------------------------- queries

    public string CheckQuery(TelemetryScope scope) =>
        "union requests, dependencies, exceptions\n" +
        "| summarize Total = count(), Requests = countif(itemType == 'request'), " +
        $"Matching = countif(itemType == 'request' and {RequestMatch(scope)})";

    /// <summary>True for a request made to the environment: its URL holds the host.</summary>
    private static string RequestMatch(TelemetryScope scope) =>
        string.IsNullOrWhiteSpace(scope.Host) ? "true" : $"url contains {Kql.Literal("//" + scope.Host.Trim() + "/")}";

    /// <summary>
    /// What keeps the environment's rows of one table, or nothing when the scope does not narrow:
    /// requests by their URL, anything else by sharing an operation with one of those requests.
    /// </summary>
    /// <remarks>
    /// The operations are matched with a semi-join rather than <c>operation_Id in (requests | …)</c>:
    /// a busy environment's week of requests, inlined as the list <c>in</c> takes, is over the query
    /// API's 53 MB limit on arguments (SEM0023). The rows being narrowed - failures, mostly - are the
    /// left side, which Kusto wants to be the smaller.
    /// </remarks>
    internal static string EnvironmentFilter(TelemetryScope scope, string table)
    {
        if (!scope.Narrows) return string.Empty;

        return table == "requests"
            ? $"| where {RequestMatch(scope)}\n"
            : $"| join kind=leftsemi (requests | where {RequestMatch(scope)} | distinct operation_Id) on operation_Id\n";
    }

    /// <summary>Failed plug-in executions, newest first - only the named plug-in types when given.</summary>
    public static string FailedPluginsQuery(TelemetryScope scope, IReadOnlyCollection<string>? pluginTypeNames) =>
        PluginRows +
        "| where success == false\n" +
        EnvironmentFilter(scope, "dependencies") +
        PluginNameFilter(pluginTypeNames) +
        "| project timestamp, id, operation_Id, name, resultCode, duration, customDimensions\n" +
        $"| order by timestamp desc\n| take {MaxRows}";

    public static string ExceptionsQuery(TelemetryScope scope) =>
        "exceptions\n" +
        EnvironmentFilter(scope, "exceptions") +
        "| project timestamp, operation_Id, operation_ParentId, operation_Name, type, outerMessage, innermostMessage, problemId, customDimensions\n" +
        $"| order by timestamp desc\n| take {MaxRows}";

    public static string FailedRequestsQuery(TelemetryScope scope) =>
        "requests\n" +
        "| where success == false\n" +
        EnvironmentFilter(scope, "requests") +
        "| project timestamp, id, operation_Id, operation_Name, name, resultCode, url, duration, customDimensions\n" +
        $"| order by timestamp desc\n| take {MaxRows}";

    /// <summary>How often the plug-in ran, how often it failed, and how long it took.</summary>
    public static string PluginSummaryQuery(TelemetryScope scope, IReadOnlyCollection<string> pluginTypeNames) =>
        PluginRows +
        EnvironmentFilter(scope, "dependencies") +
        PluginNameFilter(pluginTypeNames) +
        "| summarize Executions = count(), Failures = countif(success == false), AverageMs = avg(duration), " +
        "P95Ms = percentile(duration, 95), Last = max(timestamp)";

    /// <summary>
    /// A plug-in type's rows, matched on the type name at the start: the export may add the
    /// message or assembly after it.
    /// </summary>
    private static string PluginNameFilter(IReadOnlyCollection<string>? names) => names switch
    {
        null => string.Empty,
        { Count: 0 } => "| where false\n",
        _ => "| where " + string.Join(" or ", names.Select(n => $"name startswith {Kql.Literal(n)}")) + "\n"
    };

    // ---------------------------------------------------------------- failures

    public async Task ReadFailuresAsync(TelemetrySource source, DateTimeOffset from, DateTimeOffset to,
        FailureQuery query, FailureData data, CancellationToken ct)
    {
        var client = source.Client;
        var scope = source.Scope;

        // A solution's failures are its plug-ins'; requests and stray exceptions belong to no component.
        var scoped = query.PluginTypeNames is not null || query.PluginStepIds is not null || query.WorkflowIds is not null;
        IReadOnlyCollection<string>? names = scoped ? query.PluginTypeNames ?? new HashSet<string>() : null;

        using var plugins = await client.QueryAsync(source.AppId, FailedPluginsQuery(scope, names), from, to, ct).ConfigureAwait(false);
        using var exceptions = await client.QueryAsync(source.AppId, ExceptionsQuery(scope), from, to, ct).ConfigureAwait(false);
        using var requests = scoped
            ? TelemetryTable.Empty
            : await client.QueryAsync(source.AppId, FailedRequestsQuery(scope), from, to, ct).ConfigureAwait(false);

        foreach (var (table, what) in new[] { (plugins, "failed plug-ins"), (exceptions, "exceptions"), (requests, "failed requests") })
        {
            if (table.Rows.Count >= MaxRows) data.Notes.Add($"App Insights {what} stopped at {MaxRows:N0} rows; narrow the period to see them all.");
            if (table.PartialError is { } partial) data.Notes.Add($"App Insights {what} came back incomplete: {partial}");
        }

        data.TelemetryRowsRead += plugins.Rows.Count + exceptions.Rows.Count + requests.Rows.Count;
        data.Events.AddRange(ToFailures(plugins, exceptions, requests, includeUnmatched: !scoped));
    }

    /// <summary>
    /// The rows of the three queries as failures: each failed plug-in with the exception it threw,
    /// each failed request with the exception in its operation, and - for the whole environment -
    /// any exception neither claimed. An exception is told once, with whichever claims it first.
    /// </summary>
    internal static IReadOnlyList<FailureEvent> ToFailures(TelemetryTable plugins, TelemetryTable exceptions, TelemetryTable requests, bool includeUnmatched)
    {
        var events = new List<FailureEvent>();
        var claims = new ExceptionClaims(exceptions);
        var failedOperations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var plugin in plugins.Rows)
        {
            var operation = plugin.String(OperationIdColumn);
            var exception = claims.Claim(plugin.String("id"), operation);
            if (operation is not null) failedOperations.Add(operation);

            events.Add(PluginFailure(plugin, exception));
        }

        foreach (var request in requests.Rows)
        {
            var operation = request.String(OperationIdColumn);

            // The plug-in that failed it is already listed, with its exception.
            if (operation is not null && failedOperations.Contains(operation)) continue;

            events.Add(RequestFailure(request, claims.Claim(null, operation)));
        }

        if (includeUnmatched) events.AddRange(claims.Unclaimed.Select(ExceptionFailure));

        return events;
    }

    /// <summary>
    /// The exceptions of a read, each handed out once: to the row it was thrown under, or else to
    /// the first row of its operation that asks.
    /// </summary>
    private sealed class ExceptionClaims
    {
        private readonly HashSet<TelemetryRow> _claimed = new();
        private readonly TelemetryTable _exceptions;
        private readonly Dictionary<string, TelemetryRow> _byParent;
        private readonly ILookup<string, TelemetryRow> _byOperation;

        public ExceptionClaims(TelemetryTable exceptions)
        {
            _exceptions = exceptions;
            _byParent = exceptions.Rows
                .Where(r => !string.IsNullOrEmpty(r.String("operation_ParentId")))
                .GroupBy(r => r.String("operation_ParentId")!, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            _byOperation = exceptions.Rows
                .Where(r => !string.IsNullOrEmpty(r.String(OperationIdColumn)))
                .ToLookup(r => r.String(OperationIdColumn)!, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The exceptions nothing has claimed.</summary>
        public IEnumerable<TelemetryRow> Unclaimed => _exceptions.Rows.Where(r => !_claimed.Contains(r));

        /// <summary>The exception thrown under row <paramref name="id"/>, or else one in its operation, if not already claimed.</summary>
        public TelemetryRow? Claim(string? id, string? operation)
        {
            TelemetryRow? row = null;
            if (id is not null && _byParent.TryGetValue(id, out var own) && !_claimed.Contains(own))
            {
                row = own;
            }
            else if (operation is not null)
            {
                row = _byOperation[operation].FirstOrDefault(r => !_claimed.Contains(r));
            }

            if (row is not null) _claimed.Add(row);
            return row;
        }
    }

    /// <summary>A failed plug-in execution, with the exception it threw where there is one.</summary>
    private static FailureEvent PluginFailure(TelemetryRow plugin, TelemetryRow? exception)
    {
        var dimensions = plugin.Properties(CustomDimensionsColumn);
        var typeName = PluginTypeName(dimensions.GetValueOrDefault(PluginTypeKey) is { Length: > 0 } type ? type : plugin.String("name"));

        return new FailureEvent
        {
            Source = FailureSource.AppInsights,
            IsPlugin = true,
            ComponentKey = typeName,
            ComponentName = typeName,
            When = plugin.Date("timestamp") ?? DateTimeOffset.MinValue,
            ErrorCode = exception?.String("type") ?? plugin.String(ResultCodeColumn),
            ErrorMessage = Message(exception),
            Context = PluginContext(dimensions) ?? PluginContext(exception?.Properties(CustomDimensionsColumn)),
            OperationId = plugin.String(OperationIdColumn),
            RunName = plugin.String("id"),
            Details = exception is null ? null : Describe(exception)
        };
    }

    /// <summary>A failed request, with the exception in its operation where there is one.</summary>
    private static FailureEvent RequestFailure(TelemetryRow request, TelemetryRow? exception)
    {
        // The name is only ever "Web API Request" or "Organization Service Request"; the operation says what was asked.
        var name = request.String("operation_Name") is { Length: > 0 } op ? op : request.String("name") ?? "Request";

        return new FailureEvent
        {
            Source = FailureSource.AppInsights,
            ComponentKey = "request:" + name,
            ComponentName = name,
            When = request.Date("timestamp") ?? DateTimeOffset.MinValue,
            ErrorCode = request.String(ResultCodeColumn),
            ErrorMessage = Message(exception) ?? $"{name} returned {request.String(ResultCodeColumn)}",
            Context = "Request " + request.String(ResultCodeColumn),
            Regarding = request.String("url"),
            OperationId = request.String(OperationIdColumn),
            RunName = request.String("id"),
            Details = exception is null ? null : Describe(exception)
        };
    }

    /// <summary>An exception no plug-in or request claimed.</summary>
    private static FailureEvent ExceptionFailure(TelemetryRow exception)
    {
        var dimensions = exception.Properties(CustomDimensionsColumn);
        var name = ExceptionName(exception, dimensions);

        return new FailureEvent
        {
            Source = FailureSource.AppInsights,
            ComponentKey = "exception:" + name,
            ComponentName = name,
            When = exception.Date("timestamp") ?? DateTimeOffset.MinValue,
            ErrorCode = exception.String("type"),
            ErrorMessage = Message(exception),
            Context = dimensions.GetValueOrDefault(EntityNameKey) is { Length: > 0 } entity and not "none"
                ? $"Exception on {entity}"
                : "Exception",
            OperationId = exception.String(OperationIdColumn),
            RunName = exception.String("problemId"),
            Details = Describe(exception)
        };
    }

    /// <summary>What an exception is listed under: its operation, else what threw it, else its type.</summary>
    private static string ExceptionName(TelemetryRow exception, IReadOnlyDictionary<string, string> dimensions)
    {
        if (exception.String("operation_Name") is { Length: > 0 } operation) return operation;
        if (dimensions.GetValueOrDefault(ExceptionSourceKey) is { Length: > 0 } source) return source;
        return exception.String("type") ?? "Exception";
    }

    /// <summary>
    /// The plug-in type a dependency names: its class name, before any version, assembly or step
    /// the export adds after it. A type name holds none of the characters that start them.
    /// </summary>
    internal static string PluginTypeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "(unknown plug-in)";

        var trimmed = name.Trim();
        var end = trimmed.IndexOfAny([',', ':', ' ', '(']);
        return end > 0 ? trimmed[..end] : trimmed;
    }

    /// <summary>
    /// What the plug-in ran on, as the trace log puts it: "Creation of account", from the step
    /// name the registration tool writes ("Contoso.Validate: Creation of account") - or, for a step
    /// named otherwise, the table alone.
    /// </summary>
    internal static string? PluginContext(IReadOnlyDictionary<string, string>? dimensions)
    {
        if (dimensions is null) return null;

        if (dimensions.GetValueOrDefault(StepNameKey) is { } step && step.IndexOf(": ", StringComparison.Ordinal) is var colon and > 0 &&
            step[(colon + 2)..].Trim() is { Length: > 0 } described)
        {
            return described;
        }

        return dimensions.GetValueOrDefault(EntityNameKey) is { Length: > 0 } entity and not "none" ? entity : null;
    }

    /// <summary>The outer message, with the innermost after it where that says something more.</summary>
    private static string? Message(TelemetryRow? exception)
    {
        if (exception is null) return null;

        var outer = exception.String("outerMessage");
        var inner = exception.String("innermostMessage");

        if (string.IsNullOrWhiteSpace(outer)) return inner;
        return string.IsNullOrWhiteSpace(inner) || outer.Contains(inner, StringComparison.Ordinal) ? outer : $"{outer}\n{inner}";
    }

    /// <summary>An exception in full, for the details: type, messages, problem id and every dimension.</summary>
    internal static string Describe(TelemetryRow exception)
    {
        var text = new StringBuilder();
        text.AppendLine(exception.String("type") ?? "Exception");
        if (Message(exception) is { } message) text.AppendLine(message);
        if (exception.String("problemId") is { } problem) text.AppendLine().Append("Problem id: ").AppendLine(problem);
        if (exception.String(OperationIdColumn) is { } operation) text.Append("Operation id: ").AppendLine(operation);

        var dimensions = exception.Properties(CustomDimensionsColumn);
        if (dimensions.Count > 0)
        {
            text.AppendLine();
            foreach (var (key, value) in dimensions.OrderBy(d => d.Key, StringComparer.OrdinalIgnoreCase))
            {
                text.Append(key).Append(": ").AppendLine(value);
            }
        }

        return text.ToString().TrimEnd();
    }

    // ---------------------------------------------------------------- one plug-in

    /// <summary>Executions, failures and timings of the named plug-in types over the period.</summary>
    public static async Task<PluginTelemetrySummary> ReadPluginSummaryAsync(TelemetrySource source,
        IReadOnlyCollection<string> pluginTypeNames, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default)
    {
        using var table = await source.Client.QueryAsync(source.AppId, PluginSummaryQuery(source.Scope, pluginTypeNames), from, to, ct)
            .ConfigureAwait(false);
        if (table.Rows is not [var row, ..]) return PluginTelemetrySummary.None;

        return new PluginTelemetrySummary(
            (long)(row.Number("Executions") ?? 0),
            (long)(row.Number("Failures") ?? 0),
            row.Number("AverageMs"),
            row.Number("P95Ms"),
            row.Date("Last"));
    }
}
