using System.Text.Json.Serialization;
using PPObjectSearch.Core;

namespace PPObjectSearch.Models;

public sealed class SolutionInfo
{
    public required Guid SolutionId { get; init; }
    public required string UniqueName { get; init; }
    public required string FriendlyName { get; init; }
    public bool IsManaged { get; init; }
    public string? Version { get; init; }
    public string? PublisherName { get; init; }

    /// <summary>The publisher's customisation prefix ("contoso"), which its columns and tables carry.</summary>
    public string? PublisherPrefix { get; init; }

    /// <summary>For a patch, the solution it patches; null for a solution that is not a patch.</summary>
    public Guid? ParentSolutionId { get; init; }

    public bool IsDefaultSolution =>
        string.Equals(UniqueName, "Default", StringComparison.OrdinalIgnoreCase);

    public string DisplayLabel => IsManaged ? $"{FriendlyName}  (managed)" : FriendlyName;

    public override string ToString() => DisplayLabel;
}

/// <summary>One row of the solution's object list.</summary>
public sealed class SolutionComponentItem : ObservableObject
{
    public required string Name { get; init; }
    public string? DisplayName { get; init; }
    public required string ComponentTypeName { get; init; }

    /// <summary>
    /// The component's own categorisation within its type - "Cloud Flow" or "Business Rule" for a
    /// process, the form type for a form, the web resource kind, and so on. Null where the type
    /// has no sub-classification.
    /// </summary>
    public string? SubType { get; set; }

    /// <summary>
    /// For a process, workflow.category - 0 classic workflow, 5 cloud flow, and so on. The sub type
    /// is Dataverse's display label for it ("Modern Flow"), which is not something to match on.
    /// </summary>
    public int? ProcessCategory { get; set; }

    public int ComponentType { get; init; }
    public string? ComponentLogicalName { get; init; }
    public Guid ObjectId { get; init; }
    public string? SchemaName { get; init; }

    /// <summary>
    /// A process's solution-independent id (workflow.workflowidunique), where the summary
    /// supplies one. Exposed as {workflowIdUnique} for flow link templates, since the portals
    /// are inconsistent about which of the two flow ids they address.
    /// </summary>
    public Guid? WorkflowIdUnique { get; init; }
    public string? PrimaryEntityName { get; init; }
    public bool IsManaged { get; init; }
    public bool IsCustomizable { get; init; }
    public string? Owner { get; init; }
    public DateTimeOffset? ModifiedOn { get; init; }
    public DateTimeOffset? CreatedOn { get; init; }

    /// <summary>Absolute maker portal URL for this object, or null when no link can be built.</summary>
    public string? MakerUrl { get; set; }

    /// <summary>
    /// A flow, classic workflow, plug-in step or environment variable: a row whose changes Dataverse
    /// auditing can show, wherever the object is listed.
    /// </summary>
    [JsonIgnore]
    public bool HasAuditHistory => ObjectId != Guid.Empty && Dataverse.DataverseClient.HasAuditHistory(ComponentType);

    private bool? _hasUnmanagedLayer;
    /// <summary>
    /// Whether this object has an unmanaged customization on top of its managed layer. Null until
    /// explicitly checked - unlike <see cref="IsManaged"/> this isn't in the bulk component read,
    /// it costs one Dataverse call per object, so it is opt-in rather than loaded up front.
    /// Not persisted to the on-disk cache: it goes stale the moment anyone customizes something.
    /// </summary>
    [JsonIgnore]
    public bool? HasUnmanagedLayer
    {
        get => _hasUnmanagedLayer;
        set
        {
            if (SetProperty(ref _hasUnmanagedLayer, value)) OnPropertyChanged(nameof(UnmanagedLayerLabel));
        }
    }

    private string? _inSolutions;
    /// <summary>
    /// The listed solutions this object is in - "Contoso Core, Contoso Portal" - while the main
    /// screen lists more than one; null for one. Not cached: it depends on what is listed.
    /// </summary>
    [JsonIgnore]
    public string? InSolutions
    {
        get => _inSolutions;
        set => SetProperty(ref _inSolutions, value);
    }

    private bool _isFavourite;
    /// <summary>Starred by the user in this environment. Kept in the user library, not the cache.</summary>
    [JsonIgnore]
    public bool IsFavourite
    {
        get => _isFavourite;
        set => SetProperty(ref _isFavourite, value);
    }

    [JsonIgnore]
    public string UnmanagedLayerLabel => HasUnmanagedLayer switch
    {
        true => "Unmanaged layer",
        false => "No unmanaged layer",
        null => "Not checked"
    };

    /// <summary>Best label for the Name column - display name where there is one.</summary>
    [JsonIgnore]
    public string PrimaryLabel =>
        !string.IsNullOrWhiteSpace(DisplayName) ? DisplayName : Name;

    /// <summary>Secondary identifier shown alongside the label (logical / schema name).</summary>
    [JsonIgnore]
    public string SecondaryLabel
    {
        get
        {
            var secondary = !string.IsNullOrWhiteSpace(SchemaName) ? SchemaName : Name;
            return string.Equals(secondary, PrimaryLabel, StringComparison.Ordinal) ? string.Empty : secondary;
        }
    }

    [JsonIgnore]
    public string ManagedLabel => IsManaged ? "Managed" : "Unmanaged";

    /// <summary>Pre-computed lower-case haystack so keyword filtering stays allocation free.</summary>
    [JsonIgnore]
    public string SearchIndex { get; private set; } = string.Empty;

    public void BuildSearchIndex()
    {
        var parts = new[]
        {
            Name,
            DisplayName,
            SchemaName,
            ComponentTypeName,
            SubType,
            ComponentLogicalName,
            PrimaryEntityName,
            Owner,
            ObjectId == Guid.Empty ? null : ObjectId.ToString()
        };

        SearchIndex = string.Join(" ", parts.Where(s => !string.IsNullOrWhiteSpace(s))).ToLowerInvariant();
    }
}
