using PPObjectSearch.Core;

namespace PPObjectSearch.Models;

public enum DependencyDirection
{
    /// <summary>Things that depend on this object - it cannot be deleted while these exist.</summary>
    Dependent,

    /// <summary>Things this object needs in order to work.</summary>
    Required
}

/// <summary>One end of a dependency relationship, resolved to a name where possible.</summary>
public sealed class DependencyRef
{
    public required Guid ObjectId { get; init; }
    public required int ComponentType { get; init; }
    public required string ComponentTypeName { get; init; }
    public required DependencyDirection Direction { get; init; }

    /// <summary>Its name: from the loaded solution, or else found in the environment. Null leaves the id showing.</summary>
    public string? ResolvedName { get; set; }

    public string DisplayName => string.IsNullOrWhiteSpace(ResolvedName) ? ObjectId.ToString() : ResolvedName;

    /// <summary>The component in the loaded list, which opens on double-click; null when it is outside the solution.</summary>
    public SolutionComponentItem? Item { get; set; }

    /// <summary>The component found in the environment when it is outside the loaded solution - it opens too.</summary>
    public SolutionComponentItem? Found { get; set; }

    /// <summary>What double-click opens: the loaded component, or the one found outside the solution.</summary>
    public SolutionComponentItem? OpenTarget => Item ?? Found;

    public bool IsOutside => Item is null;

    /// <summary>
    /// How a component is named in a dependency list: its label, and for a column, form, view or
    /// anything else that belongs to a table, the table too - "Case Party Count (ect_caseparty)".
    /// </summary>
    public static string NameOf(SolutionComponentItem item) =>
        item.ComponentType != 1 && !string.IsNullOrWhiteSpace(item.PrimaryEntityName) &&
        !string.Equals(item.PrimaryEntityName, "none", StringComparison.OrdinalIgnoreCase)
            ? $"{item.PrimaryLabel} ({item.PrimaryEntityName})"
            : item.PrimaryLabel;

    public string DirectionLabel => Direction == DependencyDirection.Dependent ? "Needs this" : "This needs";
}

/// <summary>A solution that contains a given object.</summary>
public sealed class ContainingSolution
{
    public required Guid SolutionId { get; init; }
    public required string FriendlyName { get; init; }
    public required string UniqueName { get; init; }
    public bool IsManaged { get; init; }
    public string? Version { get; init; }

    public string StateLabel => IsManaged ? "Managed" : "Unmanaged";
}

/// <summary>The kind of difference one property shows between two component definitions.</summary>
public enum DefinitionChangeKind
{
    Added,
    Modified,
    Removed
}

/// <summary>
/// One property-level difference between two component definitions - either a solution layer
/// against the layer beneath it, or the same component in two environments. Where one side has
/// no definition at all, every property of the other reads as Added or Removed.
/// </summary>
public sealed class DefinitionChange
{
    public required string PropertyName { get; init; }
    public required DefinitionChangeKind Kind { get; init; }
    public string? PreviousValue { get; init; }
    public string? CurrentValue { get; init; }

    public string KindLabel => Kind switch
    {
        DefinitionChangeKind.Added => "Added",
        DefinitionChangeKind.Removed => "Removed",
        _ => "Modified"
    };

    private readonly Lazy<string> _previousText;
    private readonly Lazy<string> _currentText;
    private readonly Lazy<IReadOnlyList<DiffRow>> _diff;

    public DefinitionChange()
    {
        // Thread-safe: the diff panes bind asynchronously, so the work is done on a background
        // thread - and both panes ask at once, which must not do it twice.
        _previousText = new Lazy<string>(() => TextDiff.Prettify(PreviousValue));
        _currentText = new Lazy<string>(() => TextDiff.Prettify(CurrentValue));
        _diff = new Lazy<IReadOnlyList<DiffRow>>(() => TextDiff.Compare(PreviousText, CurrentText));
    }

    /// <summary>The before value, indented where it is JSON or XML so it can actually be read.</summary>
    public string PreviousText => _previousText.Value;

    public string CurrentText => _currentText.Value;

    /// <summary>Built on demand - a component's whole form definition is not worth diffing until
    /// someone selects that row - and off the UI thread, since a large one takes a moment.</summary>
    public IReadOnlyList<DiffRow> Diff => _diff.Value;
}

/// <summary>
/// One row of a component's solution layer stack, top (most recently applied) first. The
/// unmanaged layer is a single, environment-wide layer shared by every unmanaged customization -
/// Dataverse's own maker portal labels it "Active" rather than naming a solution.
/// </summary>
public sealed class ComponentLayer
{
    public required string SolutionName { get; init; }
    public string? PublisherName { get; init; }
    public int Order { get; init; }

    /// <summary>
    /// The component's whole definition as it stands in this layer (msdyn_componentjson), which
    /// is what makes a layer-to-layer diff possible. Null when Dataverse returns none.
    /// </summary>
    public string? ComponentJson { get; init; }

    /// <summary>Dataverse's own list of the properties this layer touched (msdyn_changes), in
    /// whatever shape it chose to return - see <see cref="ChangedProperties"/>.</summary>
    public string? ChangesRaw { get; init; }

    public bool IsUnmanagedLayer => string.Equals(SolutionName, "Active", StringComparison.OrdinalIgnoreCase);

    public string StateLabel => IsUnmanagedLayer ? "Unmanaged (Active)" : "Managed";

    public bool HasDefinition => !string.IsNullOrWhiteSpace(ComponentJson);

    // The delimiters msdyn_changes uses when it is not a JSON array.
    private static readonly char[] ChangeSeparators = [',', ';', '\n', '\r'];

    private IReadOnlyList<string>? _changedProperties;

    /// <summary>The properties named in msdyn_changes, which arrives either as a JSON array or as
    /// a delimited string depending on the component type.</summary>
    public IReadOnlyList<string> ChangedProperties => _changedProperties ??= ParseChanges(ChangesRaw);

    /// <summary>What the layers grid shows without opening the diff.</summary>
    public string ChangeSummary
    {
        get
        {
            var count = ChangedProperties.Count;
            if (count > 0) return count == 1 ? "1 property" : $"{count} properties";

            return HasDefinition ? "Full definition" : "-";
        }
    }

    private static IReadOnlyList<string> ParseChanges(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<string>();

        var trimmed = raw.Trim();

        if (trimmed.StartsWith('['))
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(trimmed);
                if (doc.RootElement.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    return doc.RootElement.EnumerateArray()
                        .Select(e => e.ValueKind == System.Text.Json.JsonValueKind.String
                            ? e.GetString()
                            : e.ToString())
                        .Where(v => !string.IsNullOrWhiteSpace(v))
                        .Select(v => v!.Trim())
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
            }
            catch (System.Text.Json.JsonException)
            {
                // Fall through to the delimited reading below.
            }
        }

        return trimmed
            .Split(ChangeSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}
