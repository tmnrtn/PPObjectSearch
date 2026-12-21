using System.ComponentModel;
using PPObjectSearch.Core;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Models;
using PPObjectSearch.Services;

namespace PPObjectSearch.ViewModels;

// What the Plug-ins tab's detail pane shows for each kind of node; each has a template in the view.

public sealed record PluginAssemblyDetail(PluginAssemblyRegistration Assembly, int TypeCount, int StepCount, int DisabledCount);

public sealed record PluginTypeDetail(PluginTypeRegistration Type, PluginAssemblyRegistration? Assembly, int StepCount, int DisabledCount);

public sealed record PluginStepDetail(
    PluginStepRegistration Step,
    PluginTypeRegistration? Type,
    PluginAssemblyRegistration? Assembly,
    ServiceEndpointRegistration? Endpoint,
    IReadOnlyList<PluginStepImageRegistration> Images)
{
    /// <summary>What runs the step: its plug-in type, or the endpoint it posts to.</summary>
    public string HandlerShown => Type?.TypeName ?? Endpoint?.Name ?? Step.Handler ?? "—";
    public string HandlerKindShown => Endpoint is not null ? "Service endpoint" : "Plug-in type";
    public bool HasImages => Images.Count > 0;
}

public sealed record PluginImageDetail(PluginStepImageRegistration Image, PluginStepRegistration? Step);

public sealed record PluginEndpointDetail(ServiceEndpointRegistration Endpoint, int StepCount);

/// <summary>A table, message or unlisted handler: what is under it.</summary>
public sealed record PluginGroupDetail(string KindLabel, string Title, int StepCount, int DisabledCount, int AsyncCount, int SyncCount)
{
    public string Summary =>
        $"{StepCount:N0} step(s): {SyncCount:N0} synchronous, {AsyncCount:N0} asynchronous" +
        (DisabledCount > 0 ? $", {DisabledCount:N0} disabled." : ".");
}

/// <summary>
/// Plug-in assemblies, their types, steps and images - and service endpoints with theirs - as the
/// Plug-in Registration Tool lists them, or arranged by table or by message to see everything
/// that runs on one. Read-only. Microsoft's own registrations are hidden unless asked for.
/// </summary>
public sealed class AdminPluginsViewModel : AdminPaneViewModel
{
    private PluginRegistrationIndex _index = new(PluginRegistrationSet.Empty);
    private PluginTreeResult _tree = new();
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private bool _rebuilding;

    public AdminPluginsViewModel(EnvironmentAdminViewModel owner, DataverseClient client) : base(owner, client)
    {
        OpenDetailsCommand = new RelayCommand(_ => OpenDetails(), _ => DetailsTarget() is not null);
        ShowUserCommand = new RelayCommand(_ => Owner.Work.Track(ShowUserAsync()),
            _ => (Detail as PluginStepDetail)?.Step.ImpersonatingUserId is not null);
        ExpandAllCommand = new RelayCommand(_ => SetExpanded(true));
        CollapseAllCommand = new RelayCommand(_ => SetExpanded(false));
    }

    public override string ExportName => "plugin-steps";

    public override IReadOnlyList<string> CsvLines() =>
        _tree.Steps.Distinct()
            .Select(s =>
            {
                var images = _index.ImagesOf(s).Select(i => $"{i.Name} ({i.ImageTypeShown}: {i.ColumnsShown})");
                return CsvExporter.Line(
                    _index.AssemblyOf(s)?.Name ?? (_index.EndpointOf(s) is not null ? "(service endpoint)" : null),
                    _index.TypeOf(s)?.TypeName ?? _index.EndpointOf(s)?.Name ?? s.Handler,
                    s.Name, s.Message, s.PrimaryTable, s.SecondaryTable, s.StageShown, s.ModeShown,
                    s.Rank?.ToString(System.Globalization.CultureInfo.InvariantCulture), s.StateLabel, s.FilteringShown, s.RunsAsShown,
                    s.Deployment, string.Join("; ", images), s.IsManaged ? "Managed" : "Unmanaged", s.Id.ToString());
            })
            .Prepend(CsvExporter.Line("Assembly", "Handler", "Step", "Message", "Table", "Secondary table", "Stage", "Mode", "Rank",
                "State", "Filtering columns", "Runs as", "Deployment", "Images", "Managed", "Step id"))
            .ToList();

    /// <summary>The selected assembly, type or step (an image's step) in its details window - trace log, App Insights.</summary>
    public RelayCommand OpenDetailsCommand { get; }

    /// <summary>The user a step runs as, on the Users tab.</summary>
    public RelayCommand ShowUserCommand { get; }

    public RelayCommand ExpandAllCommand { get; }
    public RelayCommand CollapseAllCommand { get; }

    // ---------------------------------------------------------------- filters

    /// <summary>The tree's arrangements, for its "Group by" list.</summary>
    public IReadOnlyList<PluginTreeGrouping> Groupings { get; } = Enum.GetValues<PluginTreeGrouping>();

    private PluginTreeGrouping _grouping;
    /// <summary>How the tree is arranged - by assembly, table or message. Not a filter: it sits in the tree's header.</summary>
    public PluginTreeGrouping Grouping
    {
        get => _grouping;
        set
        {
            if (SetProperty(ref _grouping, value)) ApplyFilter();
        }
    }

    private bool _showMicrosoft;
    /// <summary>
    /// Dataverse's and Microsoft's own assemblies and steps - thousands, in most environments. They
    /// are only read the first time this is ticked; until then the tab reads just the rest.
    /// </summary>
    public bool ShowMicrosoft
    {
        get => _showMicrosoft;
        set
        {
            if (!SetProperty(ref _showMicrosoft, value)) return;
            if (value && !_hasMicrosofts)
            {
                // A read already running sees the box and reads them all when it is done.
                if (!IsBusy) Owner.Work.Track(ReloadAsync());
                return;
            }

            RaiseCounts();
            ApplyFilter();
        }
    }

    /// <summary>Whether what is loaded includes Microsoft's - read whole - or only the rest.</summary>
    private bool _hasMicrosofts;

    /// <summary>Microsoft's are read, so including them is only a filter - shown as a toggle rather than the notice.</summary>
    public bool HasMicrosofts
    {
        get => _hasMicrosofts;
        private set
        {
            if (_hasMicrosofts == value) return;
            _hasMicrosofts = value;
            OnPropertyChanged();
        }
    }

    /// <summary>"Read Microsoft's too": the notice's action, until they are read.</summary>
    protected override void OnNoticeAction() => ShowMicrosoft = true;

    private PluginStepStateFilter _stateFilter;
    public PluginStepStateFilter StateFilter
    {
        get => _stateFilter;
        set
        {
            if (SetProperty(ref _stateFilter, value)) ApplyFilter();
        }
    }

    private PluginTreeOptions TreeOptions => new(Grouping, ShowMicrosoft, StateFilter, SearchText);

    private IEnumerable<PluginStepRegistration> CountedSteps =>
        _index.FilteredSteps(new PluginTreeOptions(ShowMicrosoft: ShowMicrosoft));

    public int CountAll => CountedSteps.Count();
    public int CountEnabled => CountedSteps.Count(s => s.IsEnabled);
    public int CountDisabled => CountedSteps.Count(s => !s.IsEnabled);

    private void RaiseCounts()
    {
        OnPropertyChanged(nameof(CountAll));
        OnPropertyChanged(nameof(CountEnabled));
        OnPropertyChanged(nameof(CountDisabled));
    }

    // ---------------------------------------------------------------- the tree

    private IReadOnlyList<PluginTreeNode> _roots = [];
    public IReadOnlyList<PluginTreeNode> Roots { get => _roots; private set => SetProperty(ref _roots, value); }

    /// <summary>What a search or the Disabled filter opens down to: every group, so the steps found show.</summary>
    private bool OpensEverything => !string.IsNullOrWhiteSpace(SearchText) || StateFilter == PluginStepStateFilter.Disabled;

    protected override void ApplyFilter()
    {
        var selectedKey = SelectedNode?.Key;
        var selectedId = SelectedNode?.Id;
        var tree = _index.Build(TreeOptions);
        var opens = OpensEverything;

        _rebuilding = true;
        try
        {
            foreach (var node in tree.AllNodes)
            {
                node.IsExpanded = opens ? node.Kind != PluginNodeKind.Step : _expanded.Contains(node.Key);
                node.PropertyChanged += OnNodeChanged;
            }
        }
        finally
        {
            _rebuilding = false;
        }

        _tree = tree;

        // The same row if it is still there - by key, else (after regrouping) the same registration.
        var reselect = (selectedKey is null ? null : tree.Find(selectedKey)) ?? (selectedId is { } id ? tree.Find(id) : null);
        if (reselect is not null) Reveal(reselect);
        else SelectedNode = null;

        Roots = tree.Roots;

        var shown = tree.Steps.Distinct().Count();
        ShowingSummary = Showing(shown, _index.Set.Steps.Count, "steps");

        // Until Microsoft's are read, say so above the tree, with what reading them costs.
        var stepWord = CountAll == 1 ? "step" : "steps";
        Notice = ShowMicrosoft || HasMicrosofts
            ? string.Empty
            : $"Showing your {CountAll:N0} {stepWord}. Microsoft's own registrations aren't read yet: there are thousands, so reading them takes a while.";
        NoticeAction = Notice.Length > 0 ? "Read Microsoft's too" : string.Empty;
        NoticeToolTip = Notice.Length > 0
            ? "Read Dataverse's and Microsoft's own assemblies and steps as well - thousands, in most environments, so the read takes a while"
            : string.Empty;
    }

    private void OnNodeChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not PluginTreeNode node) return;

        if (e.PropertyName == nameof(PluginTreeNode.IsSelected) && node.IsSelected)
        {
            SelectedNode = node;
        }
        else if (e.PropertyName == nameof(PluginTreeNode.IsExpanded) && !_rebuilding)
        {
            if (node.IsExpanded) _expanded.Add(node.Key);
            else _expanded.Remove(node.Key);
        }
    }

    private void SetExpanded(bool expanded)
    {
        foreach (var node in _tree.AllNodes.Where(n => n.Children.Count > 0))
        {
            // Expand all opens groups down to steps; images stay folded until asked for.
            node.IsExpanded = expanded && node.Kind != PluginNodeKind.Step;
        }
    }

    /// <summary>Opens the node's parents and selects it.</summary>
    private void Reveal(PluginTreeNode node)
    {
        for (var parent = node.Parent; parent is not null; parent = parent.Parent) parent.IsExpanded = true;
        node.IsSelected = true;
        SelectedNode = node;
    }

    // ---------------------------------------------------------------- loading

    protected override int Count => _index.Set.Steps.Count;
    protected override string Noun => "steps";

    /// <summary>
    /// The registrations that are not Microsoft's, read by id - quick; or, once Microsoft's are
    /// asked for, every one, which pages through tens of thousands of rows in a Dynamics 365
    /// environment. Refresh reads whichever is showing.
    /// </summary>
    protected override async Task LoadCoreAsync()
    {
        bool all;
        PluginRegistrationSet set;
        do
        {
            // Ticked while the quick read ran: that read is not enough, so read them all.
            all = ShowMicrosoft;
            Status = all
                ? "Reading every plug-in assembly, type, step and image, Microsoft's included - this can take a while…"
                : "Reading plug-in assemblies, types, steps and images…";
            set = all ? await Client.GetPluginRegistrationsAsync() : await Client.GetCustomPluginRegistrationsAsync();
        } while (ShowMicrosoft && !all);

        _index = new PluginRegistrationIndex(set);
        HasMicrosofts = all;
        RaiseCounts();
        ApplyFilter();
    }

    public override Guid? SelectedId => SelectedNode?.Id;
    public override string? SelectedLabel => SelectedNode?.Title;

    /// <summary>Selects the assembly, type, step, image or endpoint with this id, clearing what hides it.</summary>
    public override void SelectById(Guid id)
    {
        var node = _tree.Find(id);
        if (node is null)
        {
            var microsoft = _index.IsMicrosoft(id);
            _stateFilter = PluginStepStateFilter.All;
            OnPropertyChanged(nameof(StateFilter));
            if (microsoft && !_showMicrosoft)
            {
                _showMicrosoft = true;
                OnPropertyChanged(nameof(ShowMicrosoft));
                RaiseCounts();
            }

            if (SearchText.Length > 0) SearchText = string.Empty; // rebuilds
            else ApplyFilter();

            node = _tree.Find(id);
        }

        if (node is not null) Reveal(node);
    }

    // ---------------------------------------------------------------- the selected node

    private PluginTreeNode? _selectedNode;
    public PluginTreeNode? SelectedNode
    {
        get => _selectedNode;
        private set
        {
            if (!SetProperty(ref _selectedNode, value)) return;
            Detail = value is null ? null : DetailOf(value);
            OpenDetailsCommand.RaiseCanExecuteChanged();
            ShowUserCommand.RaiseCanExecuteChanged();
        }
    }

    private object? _detail;
    /// <summary>What the pane shows for the selected node: one of the Plugin*Detail records.</summary>
    public object? Detail { get => _detail; private set => SetProperty(ref _detail, value); }

    private object DetailOf(PluginTreeNode node)
    {
        switch (node.Item)
        {
            case PluginAssemblyRegistration assembly:
            {
                var steps = _index.TypesOf(assembly).SelectMany(t => _index.StepsOf(t.Id)).ToList();
                return new PluginAssemblyDetail(assembly, _index.TypesOf(assembly).Count, steps.Count, steps.Count(s => !s.IsEnabled));
            }
            case PluginTypeRegistration type:
            {
                var steps = _index.StepsOf(type.Id);
                return new PluginTypeDetail(type, _index.AssemblyOf(type), steps.Count, steps.Count(s => !s.IsEnabled));
            }
            case PluginStepRegistration step:
                return new PluginStepDetail(step, _index.TypeOf(step), _index.AssemblyOf(step), _index.EndpointOf(step), _index.ImagesOf(step));
            case PluginStepImageRegistration image:
                return new PluginImageDetail(image, _index.StepOf(image));
            case ServiceEndpointRegistration endpoint:
                return new PluginEndpointDetail(endpoint, _index.StepsOf(endpoint.Id).Count);
        }

        var under = node.SelfAndDescendants().Select(n => n.Item).OfType<PluginStepRegistration>().Distinct().ToList();
        var kind = node.Kind switch
        {
            PluginNodeKind.Table => "Table",
            PluginNodeKind.Message => "Message",
            _ => "Handler not listed"
        };
        return new PluginGroupDetail(kind, node.Title, under.Count, under.Count(s => !s.IsEnabled), under.Count(s => s.IsAsync),
            under.Count(s => !s.IsAsync));
    }

    /// <summary>The component the details window opens for the selection: plug-in assembly (91), type (90) or step (92).</summary>
    internal SolutionComponentItem? DetailsTarget() => Detail switch
    {
        PluginAssemblyDetail a => Component(a.Assembly.Id, 91, a.Assembly.Name),
        PluginTypeDetail t => Component(t.Type.Id, 90, t.Type.TypeName),
        PluginStepDetail { Endpoint: null } s => Component(s.Step.Id, 92, s.Step.Name),
        PluginImageDetail { Step: { IsServiceEndpointStep: false } step } => Component(step.Id, 92, step.Name),
        _ => null
    };

    private static SolutionComponentItem Component(Guid id, int componentType, string name) => new()
    {
        Name = name,
        DisplayName = name,
        ComponentType = componentType,
        ComponentTypeName = ComponentTypes.GetName(componentType),
        ObjectId = id
    };

    private void OpenDetails()
    {
        if (DetailsTarget() is not { } item) return;
        Owner.Session.OpenDetails(Owner.Session.FindLoaded(item.ObjectId) ?? item);
    }

    private Task ShowUserAsync() =>
        (Detail as PluginStepDetail)?.Step.ImpersonatingUserId is { } id ? Owner.ShowAsync(AdminTab.Users, id) : Task.CompletedTask;
}
