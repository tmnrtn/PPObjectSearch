using System.Text;

namespace PPObjectSearch.Models;

/// <summary>
/// One option of a choice, status, state or yes/no column, read out of its option set so the
/// properties pane can list it as a table row rather than a line of packed text.
/// </summary>
public sealed record ChoiceOption
{
    public required int Value { get; init; }

    /// <summary>The option's label; "(unlabelled)" for one that has never been given text.</summary>
    public required string Label { get; init; }

    public string? Description { get; init; }

    /// <summary>The option's colour as #RRGGBB, when it has a valid one.</summary>
    public string? Color { get; init; }

    /// <summary>A status option's statecode - the state it can only be set in.</summary>
    public int? State { get; init; }

    /// <summary>That statecode's label, read from the table's state column.</summary>
    public string? StateLabel { get; init; }

    /// <summary>A state option's default status - the statuscode a record moved into it takes.</summary>
    public int? DefaultStatus { get; init; }

    /// <summary>
    /// The status options belonging to a state option, as "Active (1), On hold (3)" - read from the
    /// table's status column. Null on anything that is not a state option.
    /// </summary>
    public string? Statuses { get; init; }

    /// <summary>A status option that is its state's default status.</summary>
    public bool IsDefaultForState { get; init; }

    /// <summary>What a status option is grouped under: "Active  (state 0)".</summary>
    public string StateGroup => State switch
    {
        null => "No state",
        { } state when string.IsNullOrWhiteSpace(StateLabel) => $"State {state}",
        { } state => $"{StateLabel}  (state {state})"
    };
}

/// <summary>A child component's properties and, for a choice column, its options.</summary>
public sealed record ChildDetails(IReadOnlyList<ComponentProperty> Properties, IReadOnlyList<ChoiceOption> Options)
{
    public static readonly ChildDetails Empty = new(Array.Empty<ComponentProperty>(), Array.Empty<ChoiceOption>());
}

public static class ChoiceOptionList
{
    /// <summary>True for a status column's options - each one names the state it belongs to.</summary>
    public static bool AreStatuses(IReadOnlyList<ChoiceOption> options) =>
        options.Count > 0 && options.Any(o => o.State is not null);

    /// <summary>True for a state column's options - each one names its default status.</summary>
    public static bool AreStates(IReadOnlyList<ChoiceOption> options) =>
        options.Count > 0 && options.Any(o => o.DefaultStatus is not null);

    /// <summary>
    /// The options as a tab-separated table with a header row - it pastes into Excel, a Teams or
    /// Confluence table, or a code editor as one row per option. Only the columns that say
    /// something are included: a plain choice has no state, and few options have a description.
    /// </summary>
    public static string ToTabSeparated(IReadOnlyList<ChoiceOption> options)
    {
        var statuses = AreStatuses(options);
        var states = AreStates(options);
        var described = options.Any(o => !string.IsNullOrWhiteSpace(o.Description));

        var header = new List<string> { "Value", "Label" };
        if (statuses) header.AddRange(["State", "State label", "Default for state"]);
        if (states) header.AddRange(["Default status", "Statuses"]);
        if (described) header.Add("Description");

        var text = new StringBuilder().AppendJoin('\t', header).AppendLine();

        foreach (var option in options)
        {
            var cells = new List<string?> { option.Value.ToString(System.Globalization.CultureInfo.InvariantCulture), option.Label };
            if (statuses) cells.AddRange([Number(option.State), option.StateLabel, option.IsDefaultForState ? "Yes" : ""]);
            if (states) cells.AddRange([Number(option.DefaultStatus), option.Statuses]);
            if (described) cells.Add(option.Description);

            text.AppendJoin('\t', cells.Select(Clean)).AppendLine();
        }

        return text.ToString();
    }

    private static string? Number(int? value) => value?.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>A tab or line break inside a cell would split it into two.</summary>
    private static string Clean(string? cell) =>
        string.IsNullOrEmpty(cell) ? string.Empty : cell.ReplaceLineEndings(" ").Replace('\t', ' ');
}
