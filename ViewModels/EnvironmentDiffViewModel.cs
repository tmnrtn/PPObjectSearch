using System.Collections.ObjectModel;
using PPObjectSearch.Core;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Models;
using PPObjectSearch.Services;

namespace PPObjectSearch.ViewModels;

/// <summary>One side of an environment diff: the environment, its client, and the component as listed there.</summary>
public sealed record EnvironmentDiffSide(
    string Environment,
    DataverseClient Client,
    SolutionComponentItem Item,
    EnvironmentSku Sku = EnvironmentSku.Unknown);

/// <summary>
/// The same component as it stands in two environments. Dataverse has no "give me this
/// component's definition" call, so the definition is taken from the top of each environment's
/// solution layer stack - that layer is by definition the one in effect there. The stacks
/// themselves are kept alongside, because they are usually what explains the difference.
/// </summary>
public sealed class EnvironmentDiffViewModel : DefinitionDiffViewModel
{
    private readonly DataverseClient _leftClient;
    private readonly DataverseClient _rightClient;
    private readonly SolutionComponentItem _leftItem;
    private readonly SolutionComponentItem _rightItem;

    public EnvironmentDiffViewModel(
        string componentLabel,
        string componentTypeName,
        EnvironmentDiffSide left,
        EnvironmentDiffSide right)
        : base(left.Environment, right.Environment)
    {
        ComponentLabel = componentLabel;
        ComponentTypeName = componentTypeName;
        LeftEnvironment = left.Environment;
        RightEnvironment = right.Environment;
        LeftSku = left.Sku;
        RightSku = right.Sku;

        _leftClient = left.Client;
        _rightClient = right.Client;
        _leftItem = left.Item;
        _rightItem = right.Item;

        RefreshCommand = new AsyncRelayCommand(_ => LoadAsync(), _ => !IsBusy);
    }

    public string ComponentLabel { get; }
    public string ComponentTypeName { get; }
    public string LeftEnvironment { get; }
    public string RightEnvironment { get; }
    public EnvironmentSku LeftSku { get; }
    public EnvironmentSku RightSku { get; }

    public override object? BeforeMarker => LeftSku;
    public override object? AfterMarker => RightSku;

    public AsyncRelayCommand RefreshCommand { get; }

    public ObservableCollection<ComponentLayer> LeftLayers { get; } = new();
    public ObservableCollection<ComponentLayer> RightLayers { get; } = new();

    public string Title => $"{ComponentLabel} — {LeftEnvironment} vs {RightEnvironment}";

    /// <summary>Spelled out because the two sides can carry different object ids, where the
    /// component was created separately in each environment rather than deployed.</summary>
    public string IdentityLabel => _leftItem.ObjectId == _rightItem.ObjectId
        ? $"Matched on object id {_leftItem.ObjectId}"
        : $"Matched by name - ids differ ({_leftItem.ObjectId} / {_rightItem.ObjectId})";

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            RefreshCommand?.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(EmptyHeading));
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    private string _status = string.Empty;
    public string Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(StatusLine));
        }
    }

    /// <summary>The status bar's left side: what the read found, and that the panes can be copied from.</summary>
    public string StatusLine => WithCopyHint(Status);

    private string _loadError = string.Empty;
    /// <summary>Why the layers could not be read on one side or both; empty when they were.</summary>
    public string LoadError
    {
        get => _loadError;
        private set => SetProperty(ref _loadError, value);
    }

    // What the panes' place says once read with nothing to list: they match, or why there is nothing to compare.
    private string _emptyHeading = "Not compared yet";
    private string _emptyText = "Refresh to read the component in both environments.";

    public override string EmptyHeading => this switch
    {
        { IsBusy: true } => "Reading both environments…",
        { LoadError.Length: > 0 } => "The definitions were not compared",
        _ => _emptyHeading
    };

    public override string EmptyText => this switch
    {
        { IsBusy: true } => $"The solution layers of {ComponentLabel} in {LeftEnvironment} and {RightEnvironment}.",
        { LoadError.Length: > 0 } => LoadError,
        _ => _emptyText
    };

    public async Task LoadAsync()
    {
        // Started directly as well as from Refresh; two loads at once would both fill the lists.
        if (IsBusy) return;

        LoadError = string.Empty;
        IsBusy = true;
        Status = "Loading both environments…";

        try
        {
            LeftLayers.Clear();
            RightLayers.Clear();
            ReplaceChanges(null);

            var problems = new List<string>();

            // One call per environment, run together - neither side depends on the other.
            var left = LoadLayersAsync(_leftClient, _leftItem, LeftEnvironment, problems);
            var right = LoadLayersAsync(_rightClient, _rightItem, RightEnvironment, problems);

            await Task.WhenAll(left, right);

            var leftLayers = await left;
            var rightLayers = await right;

            foreach (var layer in leftLayers ?? Enumerable.Empty<ComponentLayer>()) LeftLayers.Add(layer);
            foreach (var layer in rightLayers ?? Enumerable.Empty<ComponentLayer>()) RightLayers.Add(layer);

            // The layer lists arrive top of stack first, so the effective definition is the head.
            var leftJson = LeftLayers.FirstOrDefault()?.ComponentJson;
            var rightJson = RightLayers.FirstOrDefault()?.ComponentJson;

            ReplaceChanges(DefinitionDiff.Compare(leftJson, rightJson));

            Status = BuildStatus(leftLayers, rightLayers, leftJson, rightJson, problems);
            if (_emptyText.Length == 0) _emptyText = Status;
            if (problems.Count > 0) LoadError = string.Join(Environment.NewLine, problems);
        }
        catch (Exception ex)
        {
            // Started without anyone awaiting it, so this is the only place it can be reported.
            Services.Log.Error("Environment diff could not be loaded", ex);
            LoadError = ex.Message;
            Status = "The comparison could not be loaded - " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static async Task<IReadOnlyList<ComponentLayer>?> LoadLayersAsync(
        DataverseClient client,
        SolutionComponentItem item,
        string environment,
        List<string> problems)
    {
        try
        {
            return await client.GetComponentLayersAsync(item.ObjectId, item.ComponentType);
        }
        catch (Exception ex)
        {
            lock (problems) problems.Add($"{environment}: {ex.Message}");
            return null;
        }
    }

    private string BuildStatus(
        IReadOnlyList<ComponentLayer>? leftLayers,
        IReadOnlyList<ComponentLayer>? rightLayers,
        string? leftJson,
        string? rightJson,
        List<string> problems)
    {
        if (problems.Count > 0) return "Could not read layers - " + string.Join("; ", problems);

        // Whatever follows, nothing listed means nothing to compare - until it says they match.
        _emptyHeading = "Nothing to compare";
        _emptyText = string.Empty;

        // Null layers means the type has no mapping into the layers API at all, which is not the
        // same as a component that simply has no definition recorded.
        if (leftLayers is null || rightLayers is null)
        {
            return $"{ComponentTypeName} is not a type Dataverse exposes solution layers for, so its definition cannot be compared.";
        }

        if (leftJson is null && rightJson is null)
        {
            return "Neither environment returned a definition for this component.";
        }

        if (leftJson is null) return $"{LeftEnvironment} returned no definition, so there is nothing to compare against.";
        if (rightJson is null) return $"{RightEnvironment} returned no definition, so there is nothing to compare against.";

        if (Changes.Count == 0)
        {
            _emptyHeading = "The definitions match";
            _emptyText = $"Every property is the same in {LeftEnvironment} and {RightEnvironment}.";
            return $"The definitions match. {LeftEnvironment}: {LeftLayers.Count} layer(s), {RightEnvironment}: {RightLayers.Count} layer(s).";
        }

        var properties = Changes.Count == 1 ? "1 property differs" : $"{Changes.Count} properties differ";
        return $"{properties}. {LeftEnvironment}: {LeftLayers.Count} layer(s), {RightEnvironment}: {RightLayers.Count} layer(s).";
    }
}
