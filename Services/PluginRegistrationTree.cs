using PPObjectSearch.Core;
using PPObjectSearch.Models;

namespace PPObjectSearch.Services;

/// <summary>How the Plug-ins tab's tree is arranged.</summary>
public enum PluginTreeGrouping
{
    /// <summary>Assembly, plug-in type, step, image - as the Plug-in Registration Tool shows it.</summary>
    Assembly,

    /// <summary>Table, message, step, image: everything that runs on a table.</summary>
    Table,

    /// <summary>Message, table, step, image.</summary>
    Message
}

public enum PluginStepStateFilter { All, Enabled, Disabled }

public enum PluginNodeKind { Assembly, Type, Step, Image, Endpoint, Handler, Table, Message }

/// <summary>What the tree shows: arrangement, Microsoft's or not, step state and the search words.</summary>
public sealed record PluginTreeOptions(
    PluginTreeGrouping Grouping = PluginTreeGrouping.Assembly,
    bool ShowMicrosoft = false,
    PluginStepStateFilter State = PluginStepStateFilter.All,
    string Search = "");

/// <summary>One row of the Plug-ins tab's tree. <see cref="Item"/> is the registration it stands for, if any.</summary>
public sealed class PluginTreeNode : ObservableObject
{
    public PluginTreeNode(string key, PluginNodeKind kind, string title, object? item, Guid? id, PluginTreeNode? parent)
    {
        Key = key;
        Kind = kind;
        Title = title;
        Item = item;
        Id = id;
        Parent = parent;
    }

    /// <summary>Stable across rebuilds - "step:{id}", "table:account/message:Update" - so expansion and selection survive a filter change.</summary>
    public string Key { get; }
    public PluginNodeKind Kind { get; }

    /// <summary>The kind in words, for the details pane's heading - "Plug-in type", "Service endpoint".</summary>
    public string KindLabel => Kind switch
    {
        PluginNodeKind.Assembly => "Assembly",
        PluginNodeKind.Type => "Plug-in type",
        PluginNodeKind.Step => "Step",
        PluginNodeKind.Image => "Step image",
        PluginNodeKind.Endpoint => "Service endpoint",
        PluginNodeKind.Handler => "Handler",
        PluginNodeKind.Table => "Table",
        PluginNodeKind.Message => "Message",
        _ => Kind.ToString()
    };

    public string Title { get; }
    public string? Subtitle { get; init; }
    public object? Item { get; }
    public Guid? Id { get; }
    public PluginTreeNode? Parent { get; }
    public List<PluginTreeNode> Children { get; } = new();

    /// <summary>The steps under a group node, as filtered; null on steps and images.</summary>
    public int? StepCount { get; set; }

    public string? CountShown => StepCount switch
    {
        null => null,
        1 => "1 step",
        { } n => $"{n:N0} steps"
    };

    public bool IsDisabled => Item is PluginStepRegistration { IsEnabled: false };
    public bool IsAsync => Item is PluginStepRegistration { IsAsync: true };
    public bool IsManaged => Item switch
    {
        PluginAssemblyRegistration a => a.IsManaged,
        PluginStepRegistration s => s.IsManaged,
        PluginStepImageRegistration i => i.IsManaged,
        ServiceEndpointRegistration e => e.IsManaged,
        _ => false
    };

    /// <summary>A step on Update with no filtering columns, or an image of every column: worth a second look.</summary>
    public bool IsWarning => Item is PluginStepRegistration { RunsOnEveryColumn: true } or PluginStepImageRegistration { HasAllColumns: true };

    /// <summary>The icon glyph (Segoe Fluent) for the node's kind.</summary>
    public string Glyph => Kind switch
    {
        PluginNodeKind.Assembly => "",
        PluginNodeKind.Type => "",
        PluginNodeKind.Step => "",
        PluginNodeKind.Image => "",
        PluginNodeKind.Endpoint => "",
        PluginNodeKind.Table => "",
        PluginNodeKind.Message => "",
        _ => ""
    };

    private bool _isExpanded;
    public bool IsExpanded { get => _isExpanded; set => SetProperty(ref _isExpanded, value); }

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set => SetProperty(ref _isSelected, value); }

    public IEnumerable<PluginTreeNode> SelfAndDescendants() =>
        new[] { this }.Concat(Children.SelectMany(c => c.SelfAndDescendants()));
}

/// <summary>The tree as built, the steps it shows in tree order, and each node by registration id.</summary>
public sealed class PluginTreeResult
{
    public List<PluginTreeNode> Roots { get; } = new();
    public List<PluginStepRegistration> Steps { get; } = new();
    internal Dictionary<Guid, PluginTreeNode> ById { get; } = new();
    internal Dictionary<string, PluginTreeNode> ByKey { get; } = new(StringComparer.Ordinal);

    public PluginTreeNode? Find(Guid id) => ById.GetValueOrDefault(id);
    public PluginTreeNode? Find(string key) => ByKey.GetValueOrDefault(key);

    public IEnumerable<PluginTreeNode> AllNodes => Roots.SelectMany(r => r.SelfAndDescendants());
}

/// <summary>
/// The registrations, cross-referenced once per read: types by assembly, steps by handler, images
/// by step. <see cref="Build"/> turns them into a tree for the options given.
/// </summary>
public sealed class PluginRegistrationIndex
{
    private static readonly StringComparer Names = StringComparer.CurrentCultureIgnoreCase;

    private readonly Dictionary<Guid, PluginAssemblyRegistration> _assemblies;
    private readonly Dictionary<Guid, PluginTypeRegistration> _types;
    private readonly Dictionary<Guid, ServiceEndpointRegistration> _endpoints;
    private readonly ILookup<Guid, PluginTypeRegistration> _typesByAssembly;
    private readonly ILookup<Guid, PluginStepRegistration> _stepsByHandler;
    private readonly ILookup<Guid, PluginStepImageRegistration> _imagesByStep;
    private readonly Dictionary<Guid, string> _stepText = new();

    public PluginRegistrationIndex(PluginRegistrationSet set)
    {
        Set = set;
        _assemblies = set.Assemblies.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
        _types = set.Types.GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First());
        _endpoints = set.Endpoints.GroupBy(e => e.Id).ToDictionary(g => g.Key, g => g.First());
        _typesByAssembly = set.Types.Where(t => t.AssemblyId is not null).ToLookup(t => t.AssemblyId!.Value);
        _stepsByHandler = set.Steps.Where(s => s.HandlerId is not null).ToLookup(s => s.HandlerId!.Value);
        _imagesByStep = set.Images.ToLookup(i => i.StepId);

        foreach (var step in set.Steps) _stepText[step.Id] = StepText(step);
    }

    public PluginRegistrationSet Set { get; }

    public PluginAssemblyRegistration? AssemblyOf(PluginTypeRegistration type) =>
        type.AssemblyId is { } id ? _assemblies.GetValueOrDefault(id) : null;

    public PluginAssemblyRegistration? AssemblyOf(PluginStepRegistration step) => TypeOf(step) is { } type ? AssemblyOf(type) : null;

    public PluginTypeRegistration? TypeOf(PluginStepRegistration step) =>
        step.HandlerId is { } id ? _types.GetValueOrDefault(id) : null;

    public ServiceEndpointRegistration? EndpointOf(PluginStepRegistration step) =>
        step.HandlerId is { } id ? _endpoints.GetValueOrDefault(id) : null;

    public PluginStepRegistration? StepOf(PluginStepImageRegistration image) => Set.Steps.FirstOrDefault(s => s.Id == image.StepId);

    /// <summary>A step's images, pre-images first.</summary>
    public IReadOnlyList<PluginStepImageRegistration> ImagesOf(PluginStepRegistration step) =>
        _imagesByStep[step.Id].OrderBy(i => i.ImageType ?? 9).ThenBy(i => i.Name, Names).ToList();

    public IReadOnlyList<PluginTypeRegistration> TypesOf(PluginAssemblyRegistration assembly) =>
        _typesByAssembly[assembly.Id].OrderBy(t => t.TypeName, Names).ToList();

    public IReadOnlyList<PluginStepRegistration> StepsOf(Guid handlerId) => _stepsByHandler[handlerId].ToList();

    public bool IsMicrosoft(PluginTypeRegistration type) => type.CustomizationLevel == 0 || AssemblyOf(type)?.IsMicrosoft == true;

    /// <summary>Dataverse's own steps, and those run by Microsoft's assemblies.</summary>
    public bool IsMicrosoft(PluginStepRegistration step) =>
        step.CustomizationLevel == 0 || (TypeOf(step) is { } type && IsMicrosoft(type));

    /// <summary>Whether the registration with this id would be hidden while Microsoft's are.</summary>
    public bool IsMicrosoft(Guid id)
    {
        if (_assemblies.TryGetValue(id, out var assembly)) return assembly.IsMicrosoft;
        if (_types.TryGetValue(id, out var type)) return IsMicrosoft(type);
        if (Set.Steps.FirstOrDefault(s => s.Id == id) is { } step) return IsMicrosoft(step);
        return Set.Images.FirstOrDefault(i => i.Id == id) is { } image && StepOf(image) is { } owner && IsMicrosoft(owner);
    }

    private string StepText(PluginStepRegistration step)
    {
        var images = _imagesByStep[step.Id].SelectMany(i => new[] { i.Name, i.EntityAlias, i.Attributes });
        return string.Join(' ', new[]
            {
                step.Name, step.Description, step.Message, step.PrimaryTable, step.SecondaryTable, step.StageShown, step.ModeShown,
                step.FilteringAttributes, step.Handler, AssemblyOf(step)?.Name, step.ImpersonatingUser, step.Id.ToString()
            }.Concat(images).Where(s => !string.IsNullOrEmpty(s)));
    }

    // ---------------------------------------------------------------- building

    /// <summary>The steps the options let through, before any arranging.</summary>
    public IEnumerable<PluginStepRegistration> FilteredSteps(PluginTreeOptions options) =>
        Set.Steps.Where(s => (options.ShowMicrosoft || !IsMicrosoft(s)) && InState(s, options.State));

    private static bool InState(PluginStepRegistration step, PluginStepStateFilter state) => state switch
    {
        PluginStepStateFilter.Enabled => step.IsEnabled,
        PluginStepStateFilter.Disabled => !step.IsEnabled,
        _ => true
    };

    private bool StepMatches(PluginStepRegistration step, string search) =>
        Matches(_stepText.GetValueOrDefault(step.Id) ?? step.Name, search);

    private static bool Matches(string haystack, string search) =>
        string.IsNullOrWhiteSpace(search) ||
        Array.TrueForAll(
            search.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            term => haystack.Contains(term, StringComparison.CurrentCultureIgnoreCase));

    public PluginTreeResult Build(PluginTreeOptions options)
    {
        var result = new PluginTreeResult();

        switch (options.Grouping)
        {
            case PluginTreeGrouping.Table:
                BuildByPair(options, result, s => s.TableShown, s => s.Message ?? "(no message)", PluginNodeKind.Table, PluginNodeKind.Message);
                break;
            case PluginTreeGrouping.Message:
                BuildByPair(options, result, s => s.Message ?? "(no message)", s => s.TableShown, PluginNodeKind.Message, PluginNodeKind.Table);
                break;
            default:
                BuildByAssembly(options, result);
                break;
        }

        foreach (var node in result.AllNodes)
        {
            result.ByKey[node.Key] = node;
            if (node.Id is { } id) result.ById.TryAdd(id, node);
        }

        return result;
    }

    /// <summary>
    /// Assemblies, then service endpoints, then any handler that is neither. A type or assembly
    /// whose own name matches the search keeps all its steps; one with no step left is still
    /// listed when nothing narrows the steps, since types without steps (workflow activities,
    /// custom API handlers) are part of the picture.
    /// </summary>
    private void BuildByAssembly(PluginTreeOptions options, PluginTreeResult result)
    {
        var steps = FilteredSteps(options).ToList();
        var stepsByHandler = steps.Where(s => s.HandlerId is not null).ToLookup(s => s.HandlerId!.Value);
        var searching = !string.IsNullOrWhiteSpace(options.Search);

        foreach (var assembly in Set.Assemblies.Where(a => options.ShowMicrosoft || !a.IsMicrosoft).OrderBy(a => a.Name, Names))
        {
            if (AssemblyNode(assembly, options, stepsByHandler, result) is { } assemblyNode) result.Roots.Add(assemblyNode);
        }

        foreach (var endpoint in Set.Endpoints.OrderBy(e => e.Name, Names))
        {
            if (EndpointNode(endpoint, options, stepsByHandler, result) is { } endpointNode) result.Roots.Add(endpointNode);
        }

        // Steps whose handler was not read: a type the account cannot see, or a handler of a kind not listed here.
        var orphans = steps
            .Where(s => s.HandlerId is not { } id || (!_types.ContainsKey(id) && !_endpoints.ContainsKey(id)))
            .Where(s => !searching || StepMatches(s, options.Search))
            .GroupBy(s => s.Handler ?? "(no handler)", Names)
            .OrderBy(g => g.Key, Names);

        foreach (var group in orphans)
        {
            var node = new PluginTreeNode($"handler:{group.Key}", PluginNodeKind.Handler, group.Key, null, null, null)
            {
                Subtitle = "Handler not listed"
            };
            AddSteps(node, group.ToList(), result, bySequence: false, showHandler: false);
            result.Roots.Add(node);
        }
    }

    /// <summary>
    /// Whether a group is listed: it has steps left, or it is listed empty because nothing narrows
    /// the steps or its own name matches the search.
    /// </summary>
    private static bool IsListed(int count, PluginTreeOptions options, bool searching, bool matches) =>
        count > 0 || (options.State == PluginStepStateFilter.All && (!searching || matches));

    /// <summary>An assembly's node with its types and their steps; null when it is not listed.</summary>
    private PluginTreeNode? AssemblyNode(
        PluginAssemblyRegistration assembly, PluginTreeOptions options, ILookup<Guid, PluginStepRegistration> stepsByHandler, PluginTreeResult result)
    {
        var searching = !string.IsNullOrWhiteSpace(options.Search);
        var assemblyMatches = searching && Matches($"{assembly.Name} {assembly.Id}", options.Search);
        var assemblyNode = new PluginTreeNode($"assembly:{assembly.Id}", PluginNodeKind.Assembly, assembly.Name, assembly, assembly.Id, null)
        {
            Subtitle = string.Join(" · ", new[] { assembly.Version, assembly.Isolation, assembly.Source }.Where(s => !string.IsNullOrEmpty(s)))
        };

        foreach (var type in TypesOf(assembly).Where(t => options.ShowMicrosoft || !IsMicrosoft(t)))
        {
            var typeMatches = assemblyMatches || (searching && Matches($"{type.TypeName} {type.FriendlyName} {type.Id}", options.Search));
            var typeSteps = stepsByHandler[type.Id].Where(s => !searching || typeMatches || StepMatches(s, options.Search)).ToList();
            if (!IsListed(typeSteps.Count, options, searching, typeMatches)) continue;

            var typeNode = new PluginTreeNode($"type:{type.Id}", PluginNodeKind.Type, type.TypeName, type, type.Id, assemblyNode)
            {
                Subtitle = type.IsWorkflowActivity ? "Workflow activity" : type.ShownFriendlyName
            };
            AddSteps(typeNode, typeSteps, result, bySequence: false, showHandler: false);
            assemblyNode.Children.Add(typeNode);
        }

        if (!IsListed(assemblyNode.Children.Count, options, searching, assemblyMatches)) return null;
        assemblyNode.StepCount = assemblyNode.Children.Sum(t => t.StepCount ?? 0);
        return assemblyNode;
    }

    /// <summary>A service endpoint's node with its steps; null when it is not listed.</summary>
    private PluginTreeNode? EndpointNode(
        ServiceEndpointRegistration endpoint, PluginTreeOptions options, ILookup<Guid, PluginStepRegistration> stepsByHandler, PluginTreeResult result)
    {
        var searching = !string.IsNullOrWhiteSpace(options.Search);
        var endpointMatches = searching && Matches($"{endpoint.Name} {endpoint.Target} {endpoint.Id}", options.Search);
        var endpointSteps = stepsByHandler[endpoint.Id].Where(s => !searching || endpointMatches || StepMatches(s, options.Search)).ToList();
        if (!IsListed(endpointSteps.Count, options, searching, endpointMatches)) return null;

        var node = new PluginTreeNode($"endpoint:{endpoint.Id}", PluginNodeKind.Endpoint, endpoint.Name, endpoint, endpoint.Id, null)
        {
            Subtitle = endpoint.Contract
        };
        AddSteps(node, endpointSteps, result, bySequence: false, showHandler: false);
        return node;
    }

    /// <summary>Table then message, or message then table: only steps decide what appears.</summary>
    private void BuildByPair(
        PluginTreeOptions options, PluginTreeResult result,
        Func<PluginStepRegistration, string> outer, Func<PluginStepRegistration, string> inner,
        PluginNodeKind outerKind, PluginNodeKind innerKind)
    {
        // "table" or "message", for the nodes' keys.
        var outerKey = outerKind.ToString().ToLowerInvariant();
        var innerKey = innerKind.ToString().ToLowerInvariant();
        var steps = FilteredSteps(options).Where(s => StepMatches(s, options.Search));

        foreach (var outerGroup in steps.GroupBy(outer, Names).OrderBy(g => SortLast(g.Key), Names))
        {
            var outerNode = new PluginTreeNode($"{outerKey}:{outerGroup.Key}", outerKind, outerGroup.Key, null, null, null);

            foreach (var innerGroup in outerGroup.GroupBy(inner, Names).OrderBy(g => SortLast(g.Key), Names))
            {
                var innerNode = new PluginTreeNode(
                    $"{outerKey}:{outerGroup.Key}/{innerKey}:{innerGroup.Key}", innerKind, innerGroup.Key, null, null, outerNode);
                AddSteps(innerNode, innerGroup.ToList(), result, bySequence: true, showHandler: true);
                outerNode.Children.Add(innerNode);
            }

            outerNode.StepCount = outerNode.Children.Sum(c => c.StepCount ?? 0);
            result.Roots.Add(outerNode);
        }
    }

    /// <summary>"(any table)" and "(no message)" after the named ones.</summary>
    private static string SortLast(string name) => name.StartsWith('(') ? "￿" + name : name;

    /// <summary>
    /// A group's steps with their images. Under a table and message they run in order - stage,
    /// then rank - and name what handles them; under a type, by message and table.
    /// </summary>
    private void AddSteps(PluginTreeNode parent, List<PluginStepRegistration> steps, PluginTreeResult result, bool bySequence, bool showHandler)
    {
        var ordered = bySequence
            ? steps.OrderBy(s => s.Stage ?? int.MaxValue).ThenBy(s => s.Rank ?? int.MaxValue).ThenBy(s => s.Name, Names)
            : steps.OrderBy(s => s.Message, Names).ThenBy(s => SortLast(s.TableShown), Names)
                .ThenBy(s => s.Stage ?? int.MaxValue).ThenBy(s => s.Rank ?? int.MaxValue).ThenBy(s => s.Name, Names);

        foreach (var step in ordered)
        {
            var rank = step.Rank is { } r ? $"rank {r}" : null;
            var subtitle = showHandler
                ? string.Join(" · ", new[] { step.StageShown, step.ModeShown, rank, step.Handler }
                    .Where(s => !string.IsNullOrEmpty(s)))
                : step.Summary;

            var stepNode = new PluginTreeNode($"{parent.Key}/step:{step.Id}", PluginNodeKind.Step, step.Name, step, step.Id, parent)
            {
                Subtitle = subtitle
            };

            foreach (var image in ImagesOf(step))
            {
                stepNode.Children.Add(new PluginTreeNode($"{stepNode.Key}/image:{image.Id}", PluginNodeKind.Image, image.Name, image, image.Id, stepNode)
                {
                    Subtitle = $"{image.ImageTypeShown} · {image.ColumnsShown}"
                });
            }

            parent.Children.Add(stepNode);
            result.Steps.Add(step);
        }

        parent.StepCount = steps.Count;
    }
}
