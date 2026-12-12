using System.Globalization;
using System.Text.Json;
using PPObjectSearch.Models;

namespace PPObjectSearch.Dataverse;

public sealed partial class DataverseClient
{
    /// <summary>Most rows read per source in one period; past it the result says it is cut short.</summary>
    public const int MaxFailureRows = 5000;

    /// <summary>
    /// The failures of cloud flows, classic workflows and plug-ins between two times. Each source is
    /// read on its own; one that cannot be read is noted in <see cref="FailureData.Notes"/>.
    /// </summary>
    public async Task<FailureData> GetFailuresAsync(
        DateTimeOffset from, DateTimeOffset to, FailureQuery query,
        IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var data = new FailureData();

        async Task Source(string what, Func<Task> read)
        {
            progress?.Report($"Reading {what}...");
            try
            {
                await read().ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                data.Notes.Add($"{what} could not be read: {ex.Message}");
            }
        }

        if (query.CloudFlows) await Source("cloud flow runs", () => FlowFailuresAsync(from, to, query, data, ct)).ConfigureAwait(false);
        if (query.ClassicWorkflows) await Source("system jobs", () => ClassicFailuresAsync(from, to, query, data, ct)).ConfigureAwait(false);
        if (query.Plugins) await Source("the plug-in trace log", () => PluginFailuresAsync(from, to, query, data, ct)).ConfigureAwait(false);

        return data;
    }

    private static string Iso(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);

    /// <summary>
    /// Most rows read per source in one period whatever they hold - a bound on the time a read takes
    /// when most rows are not counted toward <see cref="MaxFailureRows"/>.
    /// </summary>
    public const int MaxScannedRows = 50000;

    /// <summary>Rows of one query, page by page, up to <see cref="MaxFailureRows"/>. True when cut short.</summary>
    private Task<bool> ReadCappedAsync(string url, Action<JsonElement> row, CancellationToken ct) =>
        ReadCappedAsync(url, item =>
        {
            row(item);
            return true;
        }, ct);

    /// <summary>
    /// Rows of one query, page by page, until <see cref="MaxFailureRows"/> of them have counted - the
    /// callback says whether each one does - or <see cref="MaxScannedRows"/> have been read. True when cut short.
    /// </summary>
    private async Task<bool> ReadCappedAsync(string url, Func<JsonElement, bool> row, CancellationToken ct)
    {
        var counted = 0;
        var scanned = 0;

        while (url.Length > 0)
        {
            using var doc = await GetJsonAsync(url, ct, Annotations.Formatted).ConfigureAwait(false);

            if (doc.RootElement.TryGetProperty("value", out var value))
            {
                foreach (var item in value.EnumerateArray())
                {
                    if (counted >= MaxFailureRows || scanned++ >= MaxScannedRows) return true;
                    if (row(item)) counted++;
                }
            }

            url = JsonHelper.GetString(doc.RootElement, "@odata.nextLink") ?? string.Empty;
        }

        return false;
    }

    private async Task FlowFailuresAsync(DateTimeOffset from, DateTimeOffset to, FailureQuery query, FailureData data, CancellationToken ct)
    {
        // Only failed runs are read, newest first, so runs that succeeded cannot crowd them out of
        // the cap; every run is counted on its own for a failure rate. A short scope is asked for by
        // id; a long one is filtered here, and the runs it leaves out do not count toward the cap.
        var few = query.WorkflowIds is { Count: > 0 and <= 40 } ids ? ids : null;
        var filter = $"starttime ge {Iso(from)} and starttime le {Iso(to)} and (status eq 'Failed' or status eq 'TimedOut')" + WorkflowFilter(few);

        var failed = new List<(Guid Workflow, JsonElement Row)>();

        var truncated = await ReadCappedAsync(
            EnvironmentUrl + ApiPath + "flowruns?$select=name,status,starttime,errorcode,errormessage,workflowid,_workflow_value&$filter=" +
            Uri.EscapeDataString(filter) + "&$orderby=starttime desc",
            row =>
            {
                if (!Guid.TryParse(JsonHelper.GetString(row, "_workflow_value"), out var workflow)) return false;
                if (query.WorkflowIds is { } scope && !scope.Contains(workflow)) return false;
                if (FlowOutcome(JsonHelper.GetString(row, "status") ?? string.Empty) != RunOutcome.Failed) return false;

                failed.Add((workflow, row.Clone()));
                return true;
            }, ct).ConfigureAwait(false);

        if (truncated) data.Notes.Add($"Cloud flows: only the newest {MaxFailureRows:N0} failed runs were read.");

        await CountFlowRunsAsync(from, to, query, few, data, ct).ConfigureAwait(false);

        var names = await GetWorkflowNamesAsync(failed.Select(f => f.Workflow).Distinct(), ct).ConfigureAwait(false);

        foreach (var (workflow, row) in failed)
        {
            data.Events.Add(new FailureEvent
            {
                Source = FailureSource.CloudFlow,
                ComponentKey = workflow.ToString(),
                ComponentName = names.TryGetValue(workflow, out var name) ? name : $"Flow {workflow.ToString()[..8]}",
                When = JsonHelper.GetDate(row, "starttime") ?? from,
                ErrorCode = JsonHelper.GetString(row, "errorcode"),
                ErrorMessage = JsonHelper.GetString(row, "errormessage"),
                RunName = JsonHelper.GetString(row, "name"),
                WorkflowId = workflow,
                FlowId = JsonHelper.GetString(row, "workflowid")
            });
        }
    }

    /// <summary>An OData clause keeping a short scope's flows, or nothing when there is none.</summary>
    private static string WorkflowFilter(IReadOnlyCollection<Guid>? few) =>
        few is null ? string.Empty : " and (" + string.Join(" or ", few.Select(id => $"_workflow_value eq {id}")) + ")";

    /// <summary>
    /// Every run in the period per flow, for a failure rate - counted by Dataverse. The flowrun table
    /// is elastic and may refuse to aggregate; then runs are read and counted here up to
    /// <see cref="MaxScannedRows"/>, and a count cut short is left out rather than shown as a rate.
    /// </summary>
    private async Task CountFlowRunsAsync(
        DateTimeOffset from, DateTimeOffset to, FailureQuery query, IReadOnlyCollection<Guid>? few, FailureData data, CancellationToken ct)
    {
        var runs = new Dictionary<Guid, int>();

        try
        {
            var scopeXml = few is null
                ? string.Empty
                : "<condition attribute='workflow' operator='in'>" + string.Concat(few.Select(id => $"<value>{id}</value>")) + "</condition>";

            foreach (var group in await AggregateAsync(
                         new AggregateQuery("flowrun", "flowruns", "flowrunid", ["workflow"], scopeXml, DateColumn: "starttime"),
                         from: from, to: to, ct: ct).ConfigureAwait(false))
            {
                if (Guid.TryParse(group.Keys[0], out var workflow)) runs[workflow] = runs.GetValueOrDefault(workflow) + (int)group.Count;
            }
        }
        catch (DataverseException ex) when (!IsAggregateLimit(ex))
        {
            // No row counts toward the failure cap, so the read stops only at the scan limit.
            var truncated = await ReadCappedAsync(
                EnvironmentUrl + ApiPath + "flowruns?$select=_workflow_value&$filter=" +
                Uri.EscapeDataString($"starttime ge {Iso(from)} and starttime le {Iso(to)}" + WorkflowFilter(few)),
                row =>
                {
                    if (Guid.TryParse(JsonHelper.GetString(row, "_workflow_value"), out var workflow)) runs[workflow] = runs.GetValueOrDefault(workflow) + 1;
                    return false;
                }, ct).ConfigureAwait(false);

            if (truncated)
            {
                data.FlowRunsRead = runs.Values.Sum();
                data.Notes.Add($"Cloud flows: over {MaxScannedRows:N0} runs in the period, too many to count here, so failure rates are not shown.");
                return;
            }
        }

        foreach (var (workflow, count) in runs)
        {
            if (query.WorkflowIds is { } scope && !scope.Contains(workflow)) continue;
            data.RunCounts[workflow.ToString()] = count;
            data.FlowRunsRead += count;
        }
    }

    private async Task ClassicFailuresAsync(DateTimeOffset from, DateTimeOffset to, FailureQuery query, FailureData data, CancellationToken ct)
    {
        // Operation type 10 is a workflow; status 31 is Failed.
        var filter = $"operationtype eq 10 and statuscode eq 31 and completedon ge {Iso(from)} and completedon le {Iso(to)}";
        var jobs = new List<JsonElement>();

        var truncated = await ReadCappedAsync(
            EnvironmentUrl + ApiPath +
            "asyncoperations?$select=name,completedon,message,friendlymessage,errorcode,_workflowactivationid_value,_regardingobjectid_value" +
            "&$filter=" + Uri.EscapeDataString(filter) + "&$orderby=completedon desc",
            row => jobs.Add(row.Clone()), ct).ConfigureAwait(false);

        if (truncated) data.Notes.Add($"Classic workflows: only the newest {MaxFailureRows:N0} failed jobs were read.");
        data.SystemJobsRead = jobs.Count;

        // A job names the activation that ran; the definition it belongs to is its parent.
        var activations = jobs.Select(j => ParseGuid(JsonHelper.GetString(j, "_workflowactivationid_value")))
            .OfType<Guid>().Distinct().ToList();
        var parents = await GetParentWorkflowsAsync(activations, ct).ConfigureAwait(false);

        foreach (var job in jobs)
        {
            var activation = ParseGuid(JsonHelper.GetString(job, "_workflowactivationid_value"));
            var (workflow, name) = activation is { } a && parents.TryGetValue(a, out var parent) ? parent : (activation ?? Guid.Empty, null);
            if (query.WorkflowIds is { } scope && !scope.Contains(workflow)) continue;

            data.Events.Add(ClassicFailureEvent(job, workflow, name, from));
        }
    }

    /// <summary>Each activation's definition - its parent workflow, or itself when it has none - and that one's name.</summary>
    private async Task<Dictionary<Guid, (Guid Id, string? Name)>> GetParentWorkflowsAsync(List<Guid> activations, CancellationToken ct)
    {
        var parents = new Dictionary<Guid, (Guid Id, string? Name)>();

        foreach (var chunk in activations.Chunk(50))
        {
            using var doc = await GetJsonAsync(
                EnvironmentUrl + ApiPath + "workflows?$select=workflowid,name,_parentworkflowid_value&$filter=" +
                InFilter("workflowid", chunk.Select(id => id.ToString())), ct).ConfigureAwait(false);

            foreach (var row in JsonHelper.Rows(doc.RootElement))
            {
                if (!Guid.TryParse(JsonHelper.GetString(row, "workflowid"), out var id)) continue;
                parents[id] = (ParseGuid(JsonHelper.GetString(row, "_parentworkflowid_value")) ?? id, JsonHelper.GetString(row, "name"));
            }
        }

        return parents;
    }

    private static FailureEvent ClassicFailureEvent(JsonElement job, Guid workflow, string? name, DateTimeOffset from)
    {
        var friendly = JsonHelper.GetString(job, "friendlymessage");

        return new FailureEvent
        {
            Source = FailureSource.ClassicWorkflow,
            ComponentKey = workflow.ToString(),
            ComponentName = name ?? JsonHelper.GetString(job, "name") ?? "System job",
            When = JsonHelper.GetDate(job, "completedon") ?? from,
            ErrorCode = JsonHelper.GetInt(job, "errorcode")?.ToString(CultureInfo.InvariantCulture) ?? JsonHelper.GetString(job, "errorcode"),
            ErrorMessage = string.IsNullOrWhiteSpace(friendly) ? JsonHelper.GetString(job, "message") : friendly,
            RunName = JsonHelper.GetString(job, "name"),
            Regarding = Label(job, "_regardingobjectid_value"),
            WorkflowId = workflow == Guid.Empty ? null : workflow
        };
    }

    private async Task PluginFailuresAsync(DateTimeOffset from, DateTimeOffset to, FailureQuery query, FailureData data, CancellationToken ct)
    {
        if (await GetPluginTraceSettingAsync(ct).ConfigureAwait(false) == PluginTraceSetting.Off)
        {
            data.Notes.Add("Plug-in tracing is off in this environment, so only failures traced before it was turned off appear.");
        }

        // Entries with an empty exception - plug-ins that ran fine - pass "ne null" too. They are
        // dropped here and do not count toward the cap, so they cannot crowd out real exceptions.
        var filter = $"createdon ge {Iso(from)} and createdon le {Iso(to)} and exceptiondetails ne null";
        var scoped = query.PluginTypeNames is not null || query.PluginStepIds is not null;
        var failures = 0;

        var truncated = await ReadCappedAsync(
            EnvironmentUrl + ApiPath +
            "plugintracelogs?$select=plugintracelogid,createdon,typename,messagename,primaryentity,exceptiondetails,pluginstepid" +
            "&$filter=" + Uri.EscapeDataString(filter) + "&$orderby=createdon desc",
            row =>
            {
                data.TraceLogsRead++;
                var exception = JsonHelper.GetString(row, "exceptiondetails");
                if (string.IsNullOrWhiteSpace(exception)) return false;
                data.TraceExceptionsRead++;

                // The trace log can name the type in full - "Contoso.Validate, Contoso.Plugins, Version=1.0.0.0, ..." -
                // where a loaded plug-in type and App Insights name only the class, which is what they are matched on.
                var typeName = AzureMonitor.DataverseExportProfile.PluginTypeName(JsonHelper.GetString(row, "typename"));
                var step = ParseGuid(JsonHelper.GetString(row, "pluginstepid"));

                if (scoped &&
                    !(query.PluginTypeNames?.Contains(typeName) ?? false) &&
                    !(step is { } s && (query.PluginStepIds?.Contains(s) ?? false)))
                {
                    return false;
                }

                var message = JsonHelper.GetString(row, "messagename");
                var table = JsonHelper.GetString(row, "primaryentity");

                data.Events.Add(new FailureEvent
                {
                    Source = FailureSource.Plugin,
                    ComponentKey = typeName,
                    ComponentName = typeName,
                    When = JsonHelper.GetDate(row, "createdon") ?? from,
                    ErrorMessage = ExceptionMessage(exception),
                    RunName = JsonHelper.GetString(row, "plugintracelogid"),
                    Context = string.IsNullOrWhiteSpace(table) || table == "none" ? message : $"{message} of {table}",
                    StepId = step
                });
                failures++;
                return true;
            }, ct).ConfigureAwait(false);

        if (truncated)
        {
            data.Notes.Add(failures >= MaxFailureRows
                ? $"Plug-ins: only the newest {MaxFailureRows:N0} traced exceptions were read."
                : $"Plug-ins: only the newest {MaxScannedRows:N0} trace log entries were read, so older exceptions are missing.");
        }
    }

    /// <summary>
    /// The component a failure belongs to, read from the environment - for one the tab has not
    /// loaded. A plug-in failure finds its type by class name, or else its step; a flow's or
    /// workflow's finds its definition. Null where the environment has no such component.
    /// </summary>
    public async Task<SolutionComponentItem?> FindFailureComponentAsync(FailureEvent failure, CancellationToken ct = default)
    {
        if (failure.Source is FailureSource.CloudFlow or FailureSource.ClassicWorkflow)
        {
            return failure.WorkflowId is { } workflowId ? await FindProcessAsync(workflowId, ct).ConfigureAwait(false) : null;
        }

        if (failure is not ({ Source: FailureSource.Plugin } or { Source: FailureSource.AppInsights, IsPlugin: true })) return null;

        using (var types = await GetJsonAsync(
                   EnvironmentUrl + ApiPath + "plugintypes?$select=plugintypeid,typename" +
                   $"&$filter=typename eq '{Escape(failure.ComponentKey)}'&$top=1", ct).ConfigureAwait(false))
        {
            foreach (var row in JsonHelper.Rows(types.RootElement))
            {
                if (ParseGuid(JsonHelper.GetString(row, "plugintypeid")) is not { } id) continue;
                return Found(id, 90, JsonHelper.GetString(row, "typename") ?? failure.ComponentKey);
            }
        }

        if (failure.StepId is not { } stepId) return null;

        using var step = await GetFoundJsonAsync(
            EnvironmentUrl + ApiPath + $"sdkmessageprocessingsteps({stepId})?$select=name", ct).ConfigureAwait(false);
        return step is null ? null : Found(stepId, 92, JsonHelper.GetString(step.RootElement, "name") ?? failure.ComponentName);
    }

    /// <summary>A flow or workflow by its workflowid, read from the environment; null where it has none.</summary>
    public async Task<SolutionComponentItem?> FindProcessAsync(Guid workflowId, CancellationToken ct = default)
    {
        using var doc = await GetFoundJsonAsync(
            EnvironmentUrl + ApiPath + $"workflows({workflowId})?$select=name,category,workflowidunique,primaryentity",
            ct).ConfigureAwait(false);
        if (doc is null) return null;

        // The category is what tells a cloud flow from a classic workflow in the details window.
        var row = doc.RootElement;
        return Found(workflowId, 29, JsonHelper.GetString(row, "name") ?? workflowId.ToString(),
            category: JsonHelper.GetInt(row, "category"),
            workflowIdUnique: ParseGuid(JsonHelper.GetString(row, "workflowidunique")),
            primaryEntity: JsonHelper.GetString(row, "primaryentity"));
    }

    private static SolutionComponentItem Found(
        Guid id, int componentType, string name, int? category = null, Guid? workflowIdUnique = null, string? primaryEntity = null) => new()
    {
        Name = name,
        DisplayName = name,
        ComponentType = componentType,
        ComponentTypeName = ComponentTypes.GetName(componentType),
        ObjectId = id,
        ProcessCategory = category,
        WorkflowIdUnique = workflowIdUnique,
        PrimaryEntityName = primaryEntity
    };

    /// <summary>One record, or null where the environment has none by that id.</summary>
    private async Task<JsonDocument?> GetFoundJsonAsync(string url, CancellationToken ct)
    {
        try
        {
            return await GetJsonAsync(url, ct).ConfigureAwait(false);
        }
        catch (DataverseException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <summary>
    /// The readable part of a trace's exception details - the line after "Message:" where the trace
    /// has one, otherwise its first non-empty line.
    /// </summary>
    internal static string ExceptionMessage(string details)
    {
        var lines = details.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

        var message = lines.Find(l => l.StartsWith("Message:", StringComparison.OrdinalIgnoreCase));
        if (message is not null && message.Length > "Message:".Length) return message["Message:".Length..].Trim();

        return lines.Find(l => !l.StartsWith("Unhandled exception", StringComparison.OrdinalIgnoreCase))
               ?? lines.FirstOrDefault()
               ?? details.Trim();
    }
}
