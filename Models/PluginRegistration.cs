namespace PPObjectSearch.Models;

/// <summary>
/// A plug-in assembly as the Plug-in Registration Tool shows it: its version, isolation and where
/// it is stored. <see cref="IsMicrosoft"/> marks Dataverse's own and Microsoft's first-party
/// assemblies, which the Plug-ins tab hides unless asked.
/// </summary>
public sealed record PluginAssemblyRegistration(
    Guid Id,
    string Name,
    string? Version,
    string? Culture,
    string? PublicKeyToken,
    string? Isolation,
    string? Source,
    string? Package,
    string? Description,
    bool IsManaged,
    int? CustomizationLevel,
    DateTimeOffset? CreatedOn,
    DateTimeOffset? ModifiedOn)
{
    /// <summary>customizationlevel 0 is the system's; Microsoft's first-party solutions name theirs Microsoft.*.</summary>
    public bool IsMicrosoft =>
        CustomizationLevel == 0 ||
        Name.StartsWith("Microsoft.", StringComparison.OrdinalIgnoreCase) ||
        Name.StartsWith("System.", StringComparison.OrdinalIgnoreCase);

    public string ManagedLabel => IsManaged ? "Managed" : "Unmanaged";
}

/// <summary>A class in an assembly that steps (or a custom API, or a classic workflow) run.</summary>
public sealed record PluginTypeRegistration(
    Guid Id,
    string TypeName,
    string? FriendlyName,
    string? Description,
    Guid? AssemblyId,
    string? Assembly,
    bool IsWorkflowActivity,
    string? WorkflowActivityGroup,
    int? CustomizationLevel)
{
    /// <summary>"Plug-in" or "Workflow activity".</summary>
    public string Kind => IsWorkflowActivity ? "Workflow activity" : "Plug-in";

    /// <summary>The friendly name where it says more than the type name; else nothing.</summary>
    public string? ShownFriendlyName =>
        string.IsNullOrWhiteSpace(FriendlyName) || string.Equals(FriendlyName, TypeName, StringComparison.Ordinal) ||
        Guid.TryParse(FriendlyName, out _)
            ? null
            : FriendlyName;
}

/// <summary>
/// A step: the message and table it runs on, when (stage), how (mode, rank) and on which
/// columns, what runs it (a plug-in type or a service endpoint) and as whom.
/// </summary>
public sealed record PluginStepRegistration(
    Guid Id,
    string Name,
    string? Description,
    string? Message,
    string? PrimaryTable,
    string? SecondaryTable,
    int? Stage,
    string? StageLabel,
    int? Mode,
    string? ModeLabel,
    int? Rank,
    bool IsEnabled,
    string? FilteringAttributes,
    string? Deployment,
    bool? AsyncAutoDelete,
    string? Configuration,
    bool HasSecureConfiguration,
    Guid? ImpersonatingUserId,
    string? ImpersonatingUser,
    Guid? HandlerId,
    string? Handler,
    string? HandlerKind,
    bool IsManaged,
    int? CustomizationLevel,
    DateTimeOffset? CreatedOn,
    DateTimeOffset? ModifiedOn)
{
    /// <summary>sdkmessageprocessingstep.mode: 0 synchronous, 1 asynchronous.</summary>
    public bool IsAsync => Mode == 1;

    /// <summary>The handler is a service endpoint (webhook, Service Bus, Event Hub) rather than a plug-in type.</summary>
    public bool IsServiceEndpointStep => string.Equals(HandlerKind, "serviceendpoint", StringComparison.OrdinalIgnoreCase);

    public string StateLabel => IsEnabled ? "Enabled" : "Disabled";
    public string ModeShown => ModeLabel ?? (IsAsync ? "Asynchronous" : "Synchronous");
    public string StageShown => StageLabel ?? Stage?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "—";
    public string TableShown => PrimaryTable ?? "(any table)";

    /// <summary>The columns the step is filtered to, one per entry; none means every column.</summary>
    public IReadOnlyList<string> FilteringColumns => SplitColumns(FilteringAttributes);

    /// <summary>
    /// Only Update (and UpdateMultiple) filter on columns. With none chosen, an Update step runs on
    /// every update, whichever columns changed - the commonest cause of plug-ins running too often.
    /// </summary>
    public bool FiltersOnColumns => Message is "Update" or "UpdateMultiple";

    public bool RunsOnEveryColumn => FiltersOnColumns && FilteringColumns.Count == 0;

    public string FilteringShown
    {
        get
        {
            var columns = FilteringColumns;
            if (columns.Count > 0) return string.Join(", ", columns);
            return FiltersOnColumns ? "All columns" : "—";
        }
    }

    public string RunsAsShown => ImpersonatingUser ?? "Calling user";

    /// <summary>"Update of account, Post-operation, Asynchronous" - the line under a step's name.</summary>
    public string Summary =>
        string.Join(" · ", new[] { Message is null ? null : $"{Message} of {TableShown}", StageShown, ModeShown, Rank is { } r ? $"rank {r}" : null }
            .Where(s => !string.IsNullOrEmpty(s)));

    internal static IReadOnlyList<string> SplitColumns(string? columns) =>
        string.IsNullOrWhiteSpace(columns)
            ? []
            : columns.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
                .ToList();
}

/// <summary>A pre- or post-image registered on a step: the columns of the row it hands the plug-in.</summary>
public sealed record PluginStepImageRegistration(
    Guid Id,
    Guid StepId,
    string Name,
    string? EntityAlias,
    int? ImageType,
    string? ImageTypeLabel,
    string? Attributes,
    string? MessagePropertyName,
    bool IsManaged)
{
    public IReadOnlyList<string> Columns => PluginStepRegistration.SplitColumns(Attributes);

    public string ImageTypeShown => ImageTypeLabel ?? ImageType switch
    {
        0 => "PreImage",
        1 => "PostImage",
        2 => "Both",
        _ => "—"
    };

    public string ColumnsShown => Columns.Count > 0 ? string.Join(", ", Columns) : "All columns";

    /// <summary>An image of every column is costly and rarely meant.</summary>
    public bool HasAllColumns => Columns.Count == 0;
}

/// <summary>A webhook, Service Bus queue or topic, or Event Hub that steps post to.</summary>
public sealed record ServiceEndpointRegistration(
    Guid Id,
    string Name,
    string? Contract,
    string? Target,
    string? Format,
    string? Auth,
    string? Description,
    bool IsManaged);

/// <summary>Everything the Plug-ins tab shows, read in one go.</summary>
public sealed record PluginRegistrationSet(
    IReadOnlyList<PluginAssemblyRegistration> Assemblies,
    IReadOnlyList<PluginTypeRegistration> Types,
    IReadOnlyList<PluginStepRegistration> Steps,
    IReadOnlyList<PluginStepImageRegistration> Images,
    IReadOnlyList<ServiceEndpointRegistration> Endpoints)
{
    public static PluginRegistrationSet Empty { get; } = new([], [], [], [], []);
}
