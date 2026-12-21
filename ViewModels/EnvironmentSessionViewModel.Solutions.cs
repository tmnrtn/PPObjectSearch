using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using PPObjectSearch.Core;
using PPObjectSearch.Models;

namespace PPObjectSearch.ViewModels;

/// <summary>
/// More than one solution on the main screen: the solution picked in the picker, and others ticked
/// beside it, listed together - each object once, saying which of them it is in. The picked
/// solution stays the one that tools needing exactly one (deployment settings, the readiness
/// check) work from; tools that take several (documentation, the diagram, Failures) take them all.
/// </summary>
public sealed partial class EnvironmentSessionViewModel
{
    /// <summary>Unique names of the other solutions to list, kept until the solution list is read.</summary>
    private List<string> _preferredMoreSolutions = [];

    /// <summary>The solutions ticked beside the picked one, in the solution list's order.</summary>
    public ObservableCollection<SolutionInfo> MoreSolutions { get; } = new();

    /// <summary>Every solution listed: the picked one first, then the ones ticked beside it.</summary>
    public IReadOnlyList<SolutionInfo> ShownSolutions =>
        SelectedSolution is { } picked ? [picked, .. MoreSolutions.Where(s => s.SolutionId != picked.SolutionId)] : [];

    /// <summary>More than one solution is listed, so each row says which it is in.</summary>
    public bool ShowsSeveralSolutions => MoreSolutions.Count > 0;

    /// <summary>"Contoso Core", or "Contoso Core and 2 more" - for status lines and headings.</summary>
    public string ShownSolutionsLabel => ShownSolutions switch
    {
        { Count: 0 } => string.Empty,
        { Count: 1 } shown => shown[0].FriendlyName,
        var shown => $"{shown[0].FriendlyName} and {shown.Count - 1:N0} more"
    };

    /// <summary>The add-solutions button: "+ Solutions", or "+2" once two are ticked.</summary>
    public string MoreSolutionsLabel => MoreSolutions.Count == 0 ? "+ Solutions" : $"+{MoreSolutions.Count:N0}";

    /// <summary>
    /// Others can be listed beside the picked solution unless it is the default solution, which
    /// already holds every component.
    /// </summary>
    public bool CanAddSolutions => SelectedSolution is { IsDefaultSolution: false };

    /// <summary>The add-solutions popup's list: every other solution but the default, ticked or not.</summary>
    public ObservableCollection<DocumentedSolution> MoreSolutionChoices { get; } = new();

    private ICollectionView? _moreSolutionChoicesView;
    /// <summary>The popup's list as its filter box narrows it.</summary>
    public ICollectionView MoreSolutionChoicesView => _moreSolutionChoicesView ??= CreateChoicesView();

    private ICollectionView CreateChoicesView()
    {
        var view = CollectionViewSource.GetDefaultView(MoreSolutionChoices);
        view.Filter = o => o is DocumentedSolution choice && MatchesSolutionFilter(choice.Solution, _moreSolutionFilter);
        return view;
    }

    private string _moreSolutionFilter = string.Empty;
    /// <summary>Narrows the popup's list by name, unique name or publisher.</summary>
    public string MoreSolutionFilter
    {
        get => _moreSolutionFilter;
        set
        {
            if (SetProperty(ref _moreSolutionFilter, value ?? string.Empty)) MoreSolutionChoicesView.Refresh();
        }
    }

    internal static bool MatchesSolutionFilter(SolutionInfo solution, string filter) =>
        string.IsNullOrWhiteSpace(filter) ||
        solution.FriendlyName.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ||
        solution.UniqueName.Contains(filter, StringComparison.OrdinalIgnoreCase) ||
        (solution.PublisherName?.Contains(filter, StringComparison.CurrentCultureIgnoreCase) ?? false);

    private bool _isMoreSolutionsOpen;
    /// <summary>The add-solutions popup is open; opening it fills its list from what is listed now.</summary>
    public bool IsMoreSolutionsOpen
    {
        get => _isMoreSolutionsOpen;
        set
        {
            if (!SetProperty(ref _isMoreSolutionsOpen, value) || !value) return;
            FillMoreSolutionChoices();
        }
    }

    /// <summary>Every solution but the picked one and the default, ticked where it is listed now.</summary>
    internal void FillMoreSolutionChoices()
    {
        _moreSolutionFilter = string.Empty;
        OnPropertyChanged(nameof(MoreSolutionFilter));

        MoreSolutionChoices.Clear();
        foreach (var solution in Solutions.Where(s => !s.IsDefaultSolution && s.SolutionId != SelectedSolution?.SolutionId))
        {
            MoreSolutionChoices.Add(new DocumentedSolution(solution)
            {
                IsChosen = MoreSolutions.Any(m => m.SolutionId == solution.SolutionId)
            });
        }

        MoreSolutionChoicesView.Refresh();
    }

    private RelayCommand? _applyMoreSolutionsCommand;
    /// <summary>"Show": lists the ticked solutions beside the picked one, and reads them.</summary>
    public RelayCommand ApplyMoreSolutionsCommand => _applyMoreSolutionsCommand ??= new RelayCommand(_ =>
    {
        IsMoreSolutionsOpen = false;
        SetMoreSolutions(MoreSolutionChoices.Where(c => c.IsChosen).Select(c => c.Solution));
    });

    private RelayCommand? _clearMoreSolutionsCommand;
    /// <summary>"Only the picked solution": lists the picked solution alone again.</summary>
    public RelayCommand ClearMoreSolutionsCommand => _clearMoreSolutionsCommand ??= new RelayCommand(_ =>
    {
        IsMoreSolutionsOpen = false;
        SetMoreSolutions([]);
    });

    /// <summary>Lists these beside the picked solution and reads the lot again - unless nothing changed.</summary>
    internal void SetMoreSolutions(IEnumerable<SolutionInfo> solutions)
    {
        var wanted = solutions
            .Where(s => !s.IsDefaultSolution && s.SolutionId != SelectedSolution?.SolutionId)
            .DistinctBy(s => s.SolutionId)
            .ToList();
        if (wanted.Select(s => s.SolutionId).SequenceEqual(MoreSolutions.Select(s => s.SolutionId))) return;

        ReplaceMoreSolutions(wanted);
        StateChanged?.Invoke(this, EventArgs.Empty);
        _ = LoadSolutionComponentsAsync();
    }

    /// <summary>Replaces the ticked solutions, and remembers them by unique name; loads nothing.</summary>
    private void ReplaceMoreSolutions(IEnumerable<SolutionInfo> solutions)
    {
        MoreSolutions.Clear();
        foreach (var solution in solutions) MoreSolutions.Add(solution);
        _preferredMoreSolutions = MoreSolutions.Select(s => s.UniqueName).ToList();
        RaiseShownSolutions();
    }

    /// <summary>
    /// After the solution list is read: the ticked solutions found again by unique name. One no
    /// longer in the environment - or now the picked one, or the default - drops out.
    /// </summary>
    private IReadOnlyList<string> RestoreMoreSolutions()
    {
        var found = new List<SolutionInfo>();
        var missing = new List<string>();
        foreach (var name in _preferredMoreSolutions)
        {
            var solution = Solutions.FirstOrDefault(s => string.Equals(s.UniqueName, name, StringComparison.OrdinalIgnoreCase));
            if (solution is null) missing.Add(name);
            else if (!solution.IsDefaultSolution && solution.SolutionId != SelectedSolution?.SolutionId) found.Add(solution);
        }

        // Only the default solution picked: it holds everything, so nothing is listed beside it.
        if (SelectedSolution is { IsDefaultSolution: true }) found.Clear();

        MoreSolutions.Clear();
        foreach (var solution in found) MoreSolutions.Add(solution);
        if (SelectedSolution is not { IsDefaultSolution: true }) _preferredMoreSolutions = found.Select(s => s.UniqueName).ToList();
        RaiseShownSolutions();
        return missing;
    }

    /// <summary>A newly picked solution is not also listed beside itself; the default solution lists alone.</summary>
    private void DropPickedFromMoreSolutions()
    {
        var keep = SelectedSolution is { IsDefaultSolution: true }
            ? []
            : MoreSolutions.Where(s => s.SolutionId != SelectedSolution?.SolutionId).ToList();
        if (keep.Count != MoreSolutions.Count) ReplaceMoreSolutions(keep);
        else RaiseShownSolutions();
    }

    private void RaiseShownSolutions()
    {
        OnPropertyChanged(nameof(ShownSolutions));
        OnPropertyChanged(nameof(ShowsSeveralSolutions));
        OnPropertyChanged(nameof(ShownSolutionsLabel));
        OnPropertyChanged(nameof(MoreSolutionsLabel));
        OnPropertyChanged(nameof(CanAddSolutions));
    }

    /// <summary>
    /// Each solution's components as one list: an object in several solutions once, with the names
    /// of the solutions it is in, and its maker portal link from the first of them.
    /// </summary>
    internal static List<(SolutionComponentItem Item, SolutionInfo From)> MergeSolutions(
        IReadOnlyList<(SolutionInfo Solution, IReadOnlyList<SolutionComponentItem> Components)> read)
    {
        var merged = new List<(SolutionComponentItem Item, SolutionInfo From)>();
        var byKey = new Dictionary<(int, Guid, string), (SolutionComponentItem Item, List<string> In)>();

        foreach (var (solution, components) in read)
        {
            foreach (var item in components)
            {
                // Components without an object id (rare) are told apart by name.
                var key = (item.ComponentType, item.ObjectId, item.ObjectId == Guid.Empty ? item.Name : string.Empty);
                if (byKey.TryGetValue(key, out var existing))
                {
                    if (!existing.In.Contains(solution.FriendlyName)) existing.In.Add(solution.FriendlyName);
                    continue;
                }

                byKey[key] = (item, [solution.FriendlyName]);
                merged.Add((item, solution));
            }
        }

        foreach (var (item, inSolutions) in byKey.Values)
        {
            item.InSolutions = read.Count > 1 ? string.Join(", ", inSolutions) : null;
        }

        return merged;
    }
}
