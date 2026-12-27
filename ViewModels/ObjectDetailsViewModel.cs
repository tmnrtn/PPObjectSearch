using System.Collections.ObjectModel;
using System.Windows;
using PPObjectSearch.Core;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Models;
using PPObjectSearch.Services;

namespace PPObjectSearch.ViewModels;

/// <summary>
/// Everything worth knowing about one object beyond its row: which solutions carry it (the
/// layering question that bites during deployments), what depends on it in both directions
/// (the question worth asking before deleting anything), and - for a table - what it owns,
/// down to the properties of each column, relationship, key, form, view, chart and dashboard.
/// </summary>
public sealed class ObjectDetailsViewModel : ObservableObject, IDisposable, Ai.IAiSelection
{
    /// <summary>The object these details are of, for Ask AI's suggestion.</summary>
    public string? SelectedNameForAi => Item.PrimaryLabel;

    /// <summary>solutioncomponent type code for a table.</summary>
    private const int TableComponentType = 1;

    private readonly DataverseClient _client;
    private readonly IReadOnlyDictionary<Guid, SolutionComponentItem> _known;

    /// <summary>
    /// Bumped on every child selection. Arrowing down a long column list starts a fetch per row,
    /// and only the last one asked for may write its results.
    /// </summary>
    private int _propertyRequest;

    public ObjectDetailsViewModel(
        DataverseClient client,
        SolutionComponentItem item,
        IReadOnlyDictionary<Guid, SolutionComponentItem> known,
        string? environmentId = null,
        Action<string?>? openUrl = null,
        EnvironmentSessionViewModel? session = null,
        DetailsShortcut? openOn = null)
    {
        _openUrl = openUrl ?? DefaultOpenUrl;
        Session = session;
        if (session is not null) session.PropertyChanged += OnSessionChanged;
        _client = client;
        _known = known;
        _environmentId = environmentId;
        Item = item;
        Kind = DetailsTabs.KindOf(item);
        SwitchKind = Switchable.KindOf(item);
        Telemetry = CreateTelemetry(session);
        _selectedTab = DetailsTabs.Resolve(Kind, openOn?.Tab ?? DetailsTab.Default, HasTelemetry);
        _preferredGroup = openOn?.Group;

        OpenLinkCommand = new RelayCommand(_ => OpenUrl(item.MakerUrl), _ => item.MakerUrl is not null);
        OpenInPowerAutomateCommand = new RelayCommand(_ => OpenUrl(FlowUrl), _ => FlowUrl is not null);
        RefreshCommand = new AsyncRelayCommand(_ => LoadAsync(), _ => !IsBusy);
        ViewLayerChangesCommand = new RelayCommand(
            p => ShowLayerChanges(p as ComponentLayer ?? SelectedLayer),
            p => (p as ComponentLayer ?? SelectedLayer) is not null);
        CopyPropertyCommand = new RelayCommand(p => CopyProperty(p as ComponentProperty));
        CopyOptionCommand = new RelayCommand(p => CopyOption(p as ChoiceOption, label: false));
        CopyOptionLabelCommand = new RelayCommand(p => CopyOption(p as ChoiceOption, label: true));
        CopyOptionsCommand = new RelayCommand(_ => CopyOptions(), _ => ChildOptions.Count > 0);
        ChildOptionsView = new System.Windows.Data.ListCollectionView(ChildOptions);
        CopyIdCommand = new RelayCommand(_ => CopyId(), _ => item.ObjectId != Guid.Empty);

        // The tab headers carry counts, which follow the collections as they load.
        Solutions.CollectionChanged += (_, _) => OnPropertyChanged(nameof(SolutionsTabCount));
        Layers.CollectionChanged += (_, _) => OnPropertyChanged(nameof(SolutionsTabCount));
        Dependents.CollectionChanged += (_, _) => OnPropertyChanged(nameof(DependencyCount));
        Runs.CollectionChanged += (_, _) => OnPropertyChanged(nameof(FailedRunCount));
        Required.CollectionChanged += (_, _) => OnPropertyChanged(nameof(DependencyCount));
        ChildGroups.CollectionChanged += (_, _) => OnPropertyChanged(nameof(ComponentCount));
    }

    public RelayCommand CopyIdCommand { get; }

    // ---------------------------------------------------------------- tabs

    /// <summary>What the object is, which decides its tabs and their order.</summary>
    public ObjectKind Kind { get; }

    private DetailsTab _selectedTab;
    /// <summary>
    /// The tab on show. It starts on the tab the caller asked for, or else the type's own first
    /// tab, and moves when a run is asked to be shown on the diagram.
    /// </summary>
    public DetailsTab SelectedTab
    {
        get => _selectedTab;
        set
        {
            if (!SetProperty(ref _selectedTab, value)) return;
            OnPropertyChanged(nameof(StatusText));
            LoadTelemetryIfShown();
        }
    }

    // ---------------------------------------------------------------- App Insights

    /// <summary>The plug-in's telemetry, where the environment has an App Insights resource chosen; read when its tab is shown.</summary>
    public PluginTelemetryViewModel? Telemetry { get; }

    public bool HasTelemetry => Telemetry is not null;

    private PluginTelemetryViewModel? CreateTelemetry(EnvironmentSessionViewModel? session)
    {
        if (!HasTraceLog || session?.AppInsightsBinding is not { } binding) return null;

        return new PluginTelemetryViewModel(
            _client.CreateAzureMonitorClient,
            binding,
            session.TelemetryScope,
            ct => _client.GetPluginTypeNamesAsync(Item.ObjectId, Item.ComponentType, ct),
            _openUrl,
            new AzureMonitor.AzurePortal(_client.Cloud.Azure, session.TenantId));
    }

    /// <summary>Telemetry is a query against Azure, so it waits until someone looks at it.</summary>
    private void LoadTelemetryIfShown()
    {
        if (SelectedTab == DetailsTab.Telemetry && Telemetry is { HasLoaded: false, IsBusy: false } telemetry) _ = telemetry.LoadAsync();
    }

    /// <summary>For a table opened on one group of its components - its columns, say.</summary>
    private readonly TableChildKind? _preferredGroup;

    /// <summary>"System jobs" for a classic workflow, whose runs are system jobs.</summary>
    public string RunsTabHeader => IsClassicWorkflow ? "System jobs" : "Run history";

    // ---------------------------------------------------------------- flow state and Power Automate

    /// <summary>The flow in Power Automate. Null for anything but a cloud flow, or where the environment id is unknown.</summary>
    public string? FlowUrl => IsCloudFlow
        ? MakerPortalLinkBuilder.BuildFlowUrl(_environmentId, Item.WorkflowIdUnique?.ToString() ?? Item.ObjectId.ToString(), _client.Cloud)
        : null;

    public bool HasFlowUrl => FlowUrl is not null;

    public RelayCommand OpenInPowerAutomateCommand { get; }

    private bool? _isFlowOn;
    /// <summary>Whether the cloud flow is turned on; null until read, and for anything else.</summary>
    public bool? IsFlowOn
    {
        get => _isFlowOn;
        private set
        {
            if (SetProperty(ref _isFlowOn, value)) OnPropertyChanged(nameof(FlowStateLabel));
        }
    }

    public string? FlowStateLabel => IsFlowOn switch
    {
        true => "On",
        false => "Off",
        null => null
    };

    // ---------------------------------------------------------------- web resource content / flow definition

    private const int WebResourceComponentType = 61;

    public bool IsWebResource => Item.ComponentType == WebResourceComponentType;

    /// <summary>Web resources have content, cloud flows a JSON definition; both show as text.</summary>
    public bool HasSource => IsWebResource || IsCloudFlow;

    public string SourceTabHeader => IsCloudFlow ? "Definition" : "Source";

    private FlowDiagramViewModel? _flowDiagram;
    /// <summary>A cloud flow drawn as the designer draws it, once its definition has been read.</summary>
    public FlowDiagramViewModel? FlowDiagram
    {
        get => _flowDiagram;
        private set
        {
            var previous = _flowDiagram;
            if (!SetProperty(ref _flowDiagram, value)) return;
            if (previous is not null) previous.PropertyChanged -= OnDiagramChanged;
            if (value is not null) value.PropertyChanged += OnDiagramChanged;
            OnPropertyChanged(nameof(HasFlowDiagram));
            OnPropertyChanged(nameof(StatusText));
            ShowRunOnDiagramCommand.RaiseCanExecuteChanged();
        }
    }

    public bool HasFlowDiagram => FlowDiagram is not null;

    private void OnDiagramChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(FlowDiagramViewModel.StatusLine)) OnPropertyChanged(nameof(StatusText));
    }

    /// <summary>
    /// The status bar: on the Design tab, the diagram's own line - the run on show and how its
    /// steps went; elsewhere, what the window read.
    /// </summary>
    public string StatusText => SelectedTab == DetailsTab.Design && FlowDiagram is { } diagram && !IsBusy
        ? diagram.StatusLine
        : Status;

    private PowerAutomate.PowerAutomateClient? _powerAutomate;
    private AsyncRelayCommand? _showRunOnDiagramCommand;

    /// <summary>A cloud flow run drawn on the Design tab, step by step, from the Power Automate API.</summary>
    public AsyncRelayCommand ShowRunOnDiagramCommand => _showRunOnDiagramCommand ??= new AsyncRelayCommand(
        p => ShowRunOnDiagramAsync(p as ProcessRun ?? SelectedRun),
        p => CanShowOnDiagram(p as ProcessRun ?? SelectedRun));

    private bool CanShowOnDiagram(ProcessRun? run) =>
        IsCloudFlow && FlowDiagram is not null && !string.IsNullOrWhiteSpace(run?.Name);

    /// <summary>The run last asked for on the diagram, to step from with ‹ and ›.</summary>
    private ProcessRun? _runOnDiagram;

    private AsyncRelayCommand? _showOlderRunCommand;
    /// <summary>The run before the one on the diagram, without going back to Runs. Runs are newest first.</summary>
    public AsyncRelayCommand ShowOlderRunCommand => _showOlderRunCommand ??= new AsyncRelayCommand(
        _ => StepRunAsync(+1), _ => NeighbourRun(+1) is not null);

    private AsyncRelayCommand? _showNewerRunCommand;
    public AsyncRelayCommand ShowNewerRunCommand => _showNewerRunCommand ??= new AsyncRelayCommand(
        _ => StepRunAsync(-1), _ => NeighbourRun(-1) is not null);

    private ProcessRun? NeighbourRun(int step)
    {
        if (_runOnDiagram is null) return null;

        // A run opened from a parent flow need not be among those listed.
        var at = Runs.IndexOf(_runOnDiagram);
        if (at < 0) return null;

        var index = at + step;
        return index >= 0 && index < Runs.Count && CanShowOnDiagram(Runs[index]) ? Runs[index] : null;
    }

    private Task StepRunAsync(int step)
    {
        if (NeighbourRun(step) is not { } run) return Task.CompletedTask;

        SelectedRun = run;
        return ShowRunOnDiagramAsync(run);
    }

    private async Task ShowRunOnDiagramAsync(ProcessRun? run)
    {
        if (run is null || FlowDiagram is not { } diagram) return;

        _runOnDiagram = run;
        ShowOlderRunCommand.RaiseCanExecuteChanged();
        ShowNewerRunCommand.RaiseCanExecuteChanged();

        SelectedTab = DetailsTab.Design;

        if (string.IsNullOrWhiteSpace(_environmentId))
        {
            diagram.SetRunNotice(
                "This environment's Power Platform id could not be found, so the run cannot be read from Power Automate. " +
                "Add it under EnvironmentIds in settings.json.", isError: true);
            return;
        }

        // The run's own record of the flow id is what Power Automate addresses it by.
        var flowId = run.FlowId ?? Item.WorkflowIdUnique?.ToString() ?? Item.ObjectId.ToString();

        diagram.SetRunNotice($"Reading run {FlowDiagramViewModel.ShortRunName(run.Name)} from Power Automate…");

        try
        {
            _powerAutomate ??= _client.CreatePowerAutomateClient();
            var detail = _failedRunDetails.TryGetValue(run.Name, out var known)
                ? known
                : await _powerAutomate.GetRunAsync(_environmentId, flowId, run.Name, CancellationToken.None);
            diagram.ShowRun(detail, _powerAutomate);
        }
        catch (Exception ex)
        {
            diagram.SetRunNotice(ex.Message, isError: true);
        }
    }

    private string _designStatus = "Reading the flow's definition…";
    /// <summary>Shown in place of the diagram while it loads, or when it could not be drawn.</summary>
    public string DesignStatus
    {
        get => _designStatus;
        private set => SetProperty(ref _designStatus, value);
    }

    private CodeLanguage _sourceLanguage;
    /// <summary>How the source is highlighted: JSON for a flow, by type for a web resource.</summary>
    public CodeLanguage SourceLanguage
    {
        get => _sourceLanguage;
        private set => SetProperty(ref _sourceLanguage, value);
    }

    /// <summary>The highlighting for a web resource type; images and the like have none.</summary>
    internal static CodeLanguage LanguageFor(int webResourceType) => webResourceType switch
    {
        1 => CodeLanguage.Html,
        2 => CodeLanguage.Css,
        3 => CodeLanguage.JavaScript,
        4 or 9 or 11 or 12 => CodeLanguage.Xml, // XML, XSL, SVG, RESX
        _ => CodeLanguage.None
    };

    /// <summary>Said in the status when a file has a language but is too big to colour.</summary>
    private static string HighlightNote(string? text, CodeLanguage language) =>
        language != CodeLanguage.None && !string.IsNullOrEmpty(text) && !CodeHighlighting.ShouldHighlight(text)
            ? " · not highlighted (too large, or minified)"
            : string.Empty;

    private string? _sourceText;
    public string? SourceText
    {
        get => _sourceText;
        private set
        {
            if (!SetProperty(ref _sourceText, value)) return;
            CopySourceCommand.RaiseCanExecuteChanged();
            SaveSourceCommand.RaiseCanExecuteChanged();
        }
    }

    private string _sourceStatus = string.Empty;
    public string SourceStatus
    {
        get => _sourceStatus;
        private set => SetProperty(ref _sourceStatus, value);
    }

    private string _sourceFileName = "content.txt";

    public RelayCommand CopySourceCommand => _copySourceCommand ??= new RelayCommand(
        _ => Status = ClipboardText.TryCopy(SourceText ?? string.Empty, out var failure)
            ? $"Copied the {SourceTabHeader.ToLowerInvariant()} ({SourceText!.Length:N0} characters)."
            : $"Could not copy - the clipboard is held by another application ({failure}).",
        _ => !string.IsNullOrEmpty(SourceText));
    private RelayCommand? _copySourceCommand;

    public RelayCommand SaveSourceCommand => _saveSourceCommand ??= new RelayCommand(_ => SaveSource(), _ => !string.IsNullOrEmpty(SourceText));
    private RelayCommand? _saveSourceCommand;

    private void SaveSource()
    {
        var extension = System.IO.Path.GetExtension(_sourceFileName);
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = _sourceFileName,
            Filter = string.IsNullOrEmpty(extension)
                ? "All files (*.*)|*.*"
                : $"{extension.TrimStart('.').ToUpperInvariant()} file (*{extension})|*{extension}|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog() != true) return;

        try
        {
            System.IO.File.WriteAllText(dialog.FileName, SourceText, new System.Text.UTF8Encoding(false));
            Status = $"Saved to {dialog.FileName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "PPObjectSearch", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Parses the definition off the UI thread - a large flow is a large document.</summary>
    private async Task LoadFlowDiagramAsync(string? definition)
    {
        FlowDiagram = null;

        if (string.IsNullOrWhiteSpace(definition))
        {
            DesignStatus = "This flow has no definition stored in Dataverse, so there is nothing to draw.";
            return;
        }

        try
        {
            var design = await Task.Run(() => FlowDesignParser.Parse(definition), CancellationToken.None);
            var diagram = new FlowDiagramViewModel(design, Item.PrimaryLabel) { EnvironmentName = Session?.Title };
            if (Session is not null) diagram.OpenChildRun = OpenChildRunAsync;
            FlowDiagram = diagram;

            var childFlowIds = diagram.ChildFlowIds();
            if (childFlowIds.Count > 0)
            {
                try
                {
                    diagram.SetChildFlowNames(await _client.GetWorkflowNamesAsync(childFlowIds, CancellationToken.None));
                }
                catch (Exception ex)
                {
                    Services.Log.Warn("Child flow names could not be read", ex);
                    // The names are a nicety; without them the cards still show the ids.
                }
            }
        }
        catch (Exception ex)
        {
            DesignStatus = "Could not draw the flow - " + ex.Message;
        }
    }

    /// <summary>
    /// Opens the flow a "Run a child flow" step called, on its diagram with the run it started -
    /// from the loaded list, or else read from the environment. Says why not where it cannot.
    /// </summary>
    private async Task<string?> OpenChildRunAsync(ChildFlowRun run)
    {
        if (Session is not { } session) return "The child flow cannot be opened from here.";

        SolutionComponentItem? flow;
        try
        {
            flow = session.FindLoaded(run.WorkflowId) ?? await _client.FindProcessAsync(run.WorkflowId, CancellationToken.None);
        }
        catch (Exception ex)
        {
            return "The child flow could not be read from the environment - " + ex.Message;
        }

        if (flow is null) return "The child flow is not in this environment - it may have been deleted since.";

        session.OpenRun(flow, run);
        return null;
    }

    /// <summary>A run to show on the diagram once the flow has loaded - one a parent flow started.</summary>
    private ChildFlowRun? _runToShow;

    public void ShowRunWhenLoaded(ChildFlowRun run) => _runToShow = run;

    /// <summary>The run asked for, picked in Run history where it is listed there.</summary>
    private async Task ShowRunAskedForAsync()
    {
        if (_runToShow is not { } wanted) return;
        _runToShow = null;

        var listed = Runs.FirstOrDefault(r => string.Equals(r.Name, wanted.RunName, StringComparison.Ordinal));
        if (listed is not null) SelectedRun = listed;

        await ShowRunOnDiagramAsync(listed ?? new ProcessRun { Name = wanted.RunName, Status = "Unknown", FlowId = wanted.FlowName });
    }

    private async Task LoadSourceAsync(List<string> problems)
    {
        SourceText = null;

        try
        {
            if (IsCloudFlow)
            {
                var flow = await _client.GetCloudFlowAsync(Item.ObjectId, CancellationToken.None);
                var definition = flow.Definition;
                _flowClientData = definition;
                IsFlowOn = flow.IsOn;
                await LoadFlowDiagramAsync(definition);
                SourceLanguage = CodeLanguage.Json;
                SourceText = string.IsNullOrWhiteSpace(definition) ? null : TextDiff.Prettify(definition);
                _sourceFileName = SafeFileName(Item.PrimaryLabel) + ".json";
                SourceStatus = SourceText is null
                    ? "This flow has no definition stored in Dataverse."
                    : $"The flow's definition (workflow.clientdata), {SourceText.Length:N0} characters." +
                      HighlightNote(SourceText, SourceLanguage);
                return;
            }

            var content = await _client.GetWebResourceContentAsync(Item.ObjectId, CancellationToken.None);
            SourceLanguage = LanguageFor(content.Type);
            SourceText = content.Text;

            // "new_/scripts/account.js" saves as "account.js".
            var leaf = content.Name.Split(PathSeparators).LastOrDefault(s => s.Length > 0) ?? content.Name;
            _sourceFileName = SafeFileName(System.IO.Path.HasExtension(leaf) ? leaf : leaf + content.FileExtension);

            SourceStatus = content.Text is null
                ? $"{content.TypeLabel} - binary content ({content.ByteCount:N0} bytes), not shown as text."
                : $"{content.Name} · {content.TypeLabel} · {content.ByteCount:N0} bytes" +
                  HighlightNote(content.Text, SourceLanguage);
        }
        catch (Exception ex)
        {
            SourceStatus = $"Could not read the {SourceTabHeader.ToLowerInvariant()} - {ex.Message}";
            problems.Add(SourceTabHeader.ToLowerInvariant() + ": " + ex.Message);
        }
    }

    /// <summary>A web resource's name is a path, split by either.</summary>
    private static readonly char[] PathSeparators = ['/', '\\'];

    private static string SafeFileName(string name)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var safe = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray()).Trim();
        return safe.Length == 0 ? "content" : safe;
    }

    // ---------------------------------------------------------------- environment variables

    /// <summary>A definition (380) or one of its value records (381).</summary>
    public bool IsEnvironmentVariable => Item.ComponentType is 380 or 381;

    private EnvironmentVariableInfo? _environmentVariable;
    public EnvironmentVariableInfo? EnvironmentVariable
    {
        get => _environmentVariable;
        private set
        {
            if (SetProperty(ref _environmentVariable, value)) RaiseEnvironmentValueCommands();
        }
    }

    private string _environmentVariableStatus = string.Empty;
    public string EnvironmentVariableStatus
    {
        get => _environmentVariableStatus;
        private set => SetProperty(ref _environmentVariableStatus, value);
    }

    private async Task LoadEnvironmentVariableAsync(List<string> problems)
    {
        try
        {
            EnvironmentVariable = await _client.GetEnvironmentVariableAsync(Item.ObjectId, Item.ComponentType == 381, CancellationToken.None);
            EnvironmentValueInput = EnvironmentVariable.CurrentValue ?? string.Empty;
            EnvironmentVariableStatus = EnvironmentVariable.ValueRecordCount > 1
                ? $"This definition has {EnvironmentVariable.ValueRecordCount} value records - there should be at most one. The first is shown."
                : EnvironmentVariable.EffectiveSource;
        }
        catch (Exception ex)
        {
            EnvironmentVariable = null;
            EnvironmentVariableStatus = "Could not read the environment variable - " + ex.Message;
            problems.Add("environment variable: " + ex.Message);
        }
    }

    // ---------------------------------------------------------------- overview

    /// <summary>Apps, agents, custom APIs, roles, choices and business process flows.</summary>
    public bool HasOverview => DetailsTabs.HasOverview(Kind);

    public ObservableCollection<OverviewProperty> OverviewProperties { get; } = new();

    /// <summary>Each part in the shape that suits it - see <see cref="OverviewPart"/>.</summary>
    public ObservableCollection<OverviewPart> OverviewSections { get; } = new();

    private string _overviewStatus = string.Empty;
    public string OverviewStatus
    {
        get => _overviewStatus;
        private set => SetProperty(ref _overviewStatus, value);
    }

    private async Task LoadOverviewAsync(List<string> problems)
    {
        OverviewProperties.Clear();
        OverviewSections.Clear();

        try
        {
            var overview = await _client.GetOverviewAsync(Item, CancellationToken.None);
            if (Kind == ObjectKind.CanvasApp) await AddSharingAsync(overview);

            foreach (var property in overview.Properties) OverviewProperties.Add(property);

            foreach (var table in overview.Tables)
            {
                var part = OverviewPart.From(table);
                if (part is OverviewTreePart tree && Kind == ObjectKind.ModelDrivenApp)
                {
                    tree.Preview = new SitemapPreview(tree, ct => _client.GetUsersAsync(ct), (id, ct) => _client.GetUserPrivilegesAsync(id, ct));
                }

                OverviewSections.Add(part);
            }

            OverviewStatus = overview.Problems.Count == 0 ? string.Empty : "Some parts could not be read - " + string.Join("; ", overview.Problems);
            problems.AddRange(overview.Problems.Select(p => "overview " + p));
        }
        catch (Exception ex)
        {
            OverviewStatus = "Could not read the overview - " + ex.Message;
            problems.Add("overview: " + ex.Message);
        }
    }

    /// <summary>
    /// Who a canvas app is shared with. Dataverse does not hold it; the Power Apps API does, for the
    /// app's owners and co-owners and for environment admins.
    /// </summary>
    private async Task AddSharingAsync(ComponentOverview overview)
    {
        if (string.IsNullOrWhiteSpace(_environmentId))
        {
            overview.Problems.Add("shared with: the environment's Power Platform id is not known, so the Power Apps API cannot be asked");
            return;
        }

        try
        {
            using var powerApps = _client.CreatePowerAppsClient();
            var permissions = await powerApps.GetAppPermissionsAsync(_environmentId, Item.ObjectId, CancellationToken.None);

            overview.Tables.Add(new OverviewTable
            {
                Title = "Shared with",
                Columns = ["Who", "Email", "Type", "Role"],
                Rows = permissions.Select(p => (IReadOnlyList<string?>)[p.Principal, p.Email, p.Type, p.Role]).ToList()
            });
        }
        catch (Exception ex) when (ex is PowerApps.PowerAppsException or System.Net.Http.HttpRequestException)
        {
            overview.Problems.Add("shared with: " + ex.Message);
        }
    }

    /// <summary>An app in the player - a canvas app's, or a model-driven app in the environment - beside the maker portal's edit link.</summary>
    public string? PlayUrl => Kind switch
    {
        ObjectKind.CanvasApp => MakerPortalLinkBuilder.BuildPlayUrl(_environmentId, Item.ObjectId, _client.Cloud),
        ObjectKind.ModelDrivenApp => $"{_client.EnvironmentUrl}/main.aspx?appid={Item.ObjectId}",
        _ => null
    };

    public bool HasPlayUrl => PlayUrl is not null;

    private RelayCommand? _playCommand;
    public RelayCommand PlayCommand => _playCommand ??= new RelayCommand(_ => OpenUrl(PlayUrl), _ => HasPlayUrl);

    /// <summary>A flow, classic workflow, plug-in step or environment variable: who changed it, from auditing.</summary>
    public bool HasAuditHistory => HasSession && Item.HasAuditHistory;

    private RelayCommand? _auditHistoryCommand;
    public RelayCommand AuditHistoryCommand => _auditHistoryCommand ??=
        new RelayCommand(_ => Session?.ShowAuditHistory(Item), _ => HasAuditHistory);

    /// <summary>A security role's members, teams and business units are managed in Environment admin.</summary>
    public bool CanShowRoleInAdmin => Kind == ObjectKind.SecurityRole && HasSession && Item.ObjectId != Guid.Empty;

    private RelayCommand? _showRoleInAdminCommand;
    public RelayCommand ShowRoleInAdminCommand => _showRoleInAdminCommand ??=
        new RelayCommand(_ => Session?.ShowRoleInAdmin(Item.ObjectId), _ => CanShowRoleInAdmin);

    // ---------------------------------------------------------------- dependency graph

    private RelayCommand? _exploreDependenciesCommand;
    /// <summary>The dependency tree in both directions, and what breaks if this is removed.</summary>
    public RelayCommand ExploreDependenciesCommand => _exploreDependenciesCommand ??= new RelayCommand(_ =>
    {
        var viewModel = new DependencyExplorerViewModel(_client, Item, _known,
            Session is { } session ? item => session.OpenDetails(item) : null, Session);

        new Views.DependencyExplorerView { DataContext = viewModel }.Open();
    });

    // ---------------------------------------------------------------- find usages

    private RelayCommand? _findUsagesCommand;
    /// <summary>Searches the session's loaded definitions for a name - a column, a variable's schema name.</summary>
    public RelayCommand FindUsagesCommand => _findUsagesCommand ??= new RelayCommand(
        p => Session?.OpenContentSearch(p as string), p => HasSession && p is string { Length: > 0 });

    // ---------------------------------------------------------------- connection references

    private string? _flowClientData;

    /// <summary>A cloud flow lists the references it uses; a connection reference shows itself.</summary>
    public bool HasConnections => Kind is ObjectKind.CloudFlow or ObjectKind.ConnectionReference;

    public ObservableCollection<ConnectionReferenceRow> ConnectionRows { get; } = new();

    public string ConnectionsTabCount => ConnectionRows.Count.ToString("N0");

    private string _connectionsStatus = string.Empty;
    public string ConnectionsStatus
    {
        get => _connectionsStatus;
        private set => SetProperty(ref _connectionsStatus, value);
    }

    private RelayCommand? _copyConnectionLogicalNameCommand;
    public RelayCommand CopyConnectionLogicalNameCommand => _copyConnectionLogicalNameCommand ??= new RelayCommand(
        p => CopyValue("logical name", (p as ConnectionReferenceRow)?.LogicalName), p => p is ConnectionReferenceRow);

    private RelayCommand? _copyConnectionIdCommand;
    public RelayCommand CopyConnectionIdCommand => _copyConnectionIdCommand ??= new RelayCommand(
        p => CopyValue("connection id", (p as ConnectionReferenceRow)?.ConnectionId),
        p => p is ConnectionReferenceRow { ConnectionId.Length: > 0 });

    private void CopyValue(string what, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;

        Status = ClipboardText.TryCopy(value, out var failure)
            ? $"Copied {what}: {value}"
            : $"Could not copy the {what} - the clipboard is held by another application ({failure}).";
    }

    private bool _hasBrokenConnection;
    /// <summary>A reference with no connection, or one in error - the usual reason a flow will not turn on.</summary>
    public bool HasBrokenConnection
    {
        get => _hasBrokenConnection;
        private set => SetProperty(ref _hasBrokenConnection, value);
    }

    private async Task LoadConnectionsAsync(List<string> problems)
    {
        ConnectionRows.Clear();
        HasBrokenConnection = false;

        try
        {
            IReadOnlyList<ConnectionReferenceInfo> references;

            if (Kind == ObjectKind.ConnectionReference)
            {
                references = await _client.GetConnectionReferencesAsync(new[] { Item.ObjectId }, CancellationToken.None);
            }
            else
            {
                // The definition was read for the Definition tab; a flow opened elsewhere reads it now.
                _flowClientData ??= (await _client.GetCloudFlowAsync(Item.ObjectId, CancellationToken.None)).Definition;
                var names = DataverseClient.ConnectionReferenceNames(_flowClientData);

                if (names.Count == 0)
                {
                    ConnectionsStatus = "This flow uses no connection references - its connections, if any, are embedded in it.";
                    OnPropertyChanged(nameof(ConnectionsTabCount));
                    return;
                }

                references = await _client.GetConnectionReferencesByNameAsync(names, CancellationToken.None);
                var missing = names.Where(n => !references.Any(r => string.Equals(r.LogicalName, n, StringComparison.OrdinalIgnoreCase))).ToList();
                if (missing.Count > 0)
                {
                    problems.Add("connection references not found in this environment: " + string.Join(", ", missing));
                }
            }

            var (connections, connectionProblem) = await ReadConnectionsAsync(references);

            foreach (var reference in references.OrderBy(r => r.Label, StringComparer.CurrentCultureIgnoreCase))
            {
                ConnectionRows.Add(new ConnectionReferenceRow
                {
                    Reference = reference,
                    Connection = connections?.FirstOrDefault(c =>
                        string.Equals(c.Name, reference.ConnectionId, StringComparison.OrdinalIgnoreCase)),
                    ConnectionsKnown = connections is not null
                });
            }

            HasBrokenConnection = ConnectionRows.Any(r => r.IsBroken);
            var broken = ConnectionRows.Count(r => r.IsBroken);

            ConnectionsStatus =
                (broken == 0
                    ? $"{ConnectionRows.Count:N0} connection reference(s)."
                    : $"{broken:N0} of {ConnectionRows.Count:N0} connection reference(s) have no working connection" +
                      BrokenConnectionConsequence()) +
                (connectionProblem is null ? string.Empty : $" ({connectionProblem}.)");
        }
        catch (Exception ex)
        {
            ConnectionsStatus = "Could not read the connection references - " + ex.Message;
            problems.Add("connections: " + ex.Message);
        }

        OnPropertyChanged(nameof(ConnectionsTabCount));
    }

    /// <summary>
    /// The environment's connections, for the status of those the references are bound to - or
    /// why they were not read. Their status is Power Automate's to tell; without it a bound
    /// reference reads as bound.
    /// </summary>
    private async Task<(IReadOnlyList<ConnectionInfo>? Connections, string? Problem)> ReadConnectionsAsync(
        IReadOnlyList<ConnectionReferenceInfo> references)
    {
        if (!references.Any(r => r.HasConnection)) return (null, null);

        if (string.IsNullOrWhiteSpace(_environmentId))
        {
            return (null, "the environment id is not known, so connection status was not read");
        }

        try
        {
            _powerAutomate ??= _client.CreatePowerAutomateClient();
            return (await _powerAutomate.GetConnectionsAsync(_environmentId, CancellationToken.None), null);
        }
        catch (Exception ex)
        {
            return (null, "connection status could not be read - " + ex.Message);
        }
    }

    /// <summary>What a broken reference means for this object, ending the sentence that counts them.</summary>
    private string BrokenConnectionConsequence()
    {
        if (!IsCloudFlow) return ".";

        return IsFlowOn == false
            ? " - which is why this flow is off, or will not stay on. Bind them in the solution, then turn it on."
            : " - the flow fails when it reaches a step that uses them.";
    }

    // ---------------------------------------------------------------- quick actions

    /// <summary>What kind of on/off switch this object has, if any.</summary>
    public SwitchableKind? SwitchKind { get; }

    /// <summary>Offered only from a session, whose write guard and account the change goes through.</summary>
    public bool HasSwitch => SwitchKind is not null && HasSession;

    private bool? _isSwitchedOn;
    public bool? IsSwitchedOn
    {
        get => _isSwitchedOn;
        private set
        {
            if (!SetProperty(ref _isSwitchedOn, value)) return;
            OnPropertyChanged(nameof(SwitchStateLabel));
            OnPropertyChanged(nameof(OtherSwitchStateLabel));
            OnPropertyChanged(nameof(SwitchButtonLabel));
            OnPropertyChanged(nameof(SwitchButtonText));
            OnPropertyChanged(nameof(SwitchToolTip));
            ToggleSwitchCommand.RaiseCanExecuteChanged();
        }
    }

    /// <summary>The header button: it asks before it writes, so its label ends in an ellipsis.</summary>
    public string SwitchButtonText => SwitchButtonLabel.Length == 0 ? string.Empty : SwitchButtonLabel + "…";

    /// <summary>"Turns the flow off in Contoso. Asks first; recorded in the run log."</summary>
    public string? SwitchToolTip => SwitchKind is { } kind && Session is { } session
        ? WriteConfirmation.ToolTip(EnvironmentSessionViewModel.Describe(kind, IsSwitchedOn != true), session.Title)
        : null;

    public string? SwitchStateLabel => (SwitchKind, IsSwitchedOn) switch
    {
        ({ } kind, true) => Switchable.States(kind).On,
        ({ } kind, false) => Switchable.States(kind).Off,
        _ => null
    };

    /// <summary>The state chip for anything but a cloud flow, which has its own.</summary>
    public string? OtherSwitchStateLabel => IsCloudFlow ? null : SwitchStateLabel;

    public string SwitchButtonLabel => (SwitchKind, IsSwitchedOn) switch
    {
        ({ } kind, true) => Switchable.Verbs(kind).Off,
        ({ } kind, _) => Switchable.Verbs(kind).On,
        _ => string.Empty
    };

    private AsyncRelayCommand? _toggleSwitchCommand;
    public AsyncRelayCommand ToggleSwitchCommand => _toggleSwitchCommand ??= new AsyncRelayCommand(
        _ => ToggleSwitchAsync(), _ => HasSwitch && IsSwitchedOn is not null && !_isWriting);

    private bool _isWriting;

    private QuickActions? _quickActions;
    private QuickActions Actions => _quickActions ??= new QuickActions(_client, Session?.AccountName);

    private async Task LoadSwitchStateAsync(List<string> problems)
    {
        try
        {
            var states = await _client.GetSwitchStatesAsync(SwitchKind!.Value, new[] { Item.ObjectId }, CancellationToken.None);
            IsSwitchedOn = states.TryGetValue(Item.ObjectId, out var on) ? on : null;
            if (IsCloudFlow && IsSwitchedOn is { } flowOn) IsFlowOn = flowOn;
        }
        catch (Exception ex)
        {
            IsSwitchedOn = null;
            problems.Add("state: " + ex.Message);
        }
    }

    private async Task ToggleSwitchAsync()
    {
        if (Session is null || SwitchKind is not { } kind || IsSwitchedOn is not { } on) return;

        var verb = SwitchButtonLabel;
        if (!await WriteConfirmation.AskAsync(Session, verb, $"{verb} {Item.DisplayName ?? Item.Name}?")) return;

        _isWriting = true;
        ToggleSwitchCommand.RaiseCanExecuteChanged();
        Status = $"{verb}…";

        try
        {
            await Actions.SetStateAsync(Item, kind, !on, CancellationToken.None);
            IsSwitchedOn = !on;
            if (IsCloudFlow) IsFlowOn = !on;
            Status = $"{verb} - done. {SwitchStateLabel} now.";
        }
        catch (Exception ex)
        {
            Status = $"Could not {verb.ToLowerInvariant()} - {ex.Message}";
        }
        finally
        {
            _isWriting = false;
            ToggleSwitchCommand.RaiseCanExecuteChanged();
        }
    }

    private string _environmentValueInput = string.Empty;
    /// <summary>The value to set, edited in the Value tab.</summary>
    public string EnvironmentValueInput
    {
        get => _environmentValueInput;
        set
        {
            if (SetProperty(ref _environmentValueInput, value)) EnvironmentValueError = null;
        }
    }

    private string? _environmentValueError;
    public string? EnvironmentValueError
    {
        get => _environmentValueError;
        private set => SetProperty(ref _environmentValueError, value);
    }

    /// <summary>Secrets are Key Vault references and are left to the maker portal.</summary>
    public bool CanEditEnvironmentValue => HasSession && EnvironmentVariable is { IsSecret: false };

    public string SetValueToolTip =>
        $"Sets the current value in {Session?.Title}. Checked against the variable's type; asks first; recorded in the run log.";

    public string RemoveValueToolTip =>
        $"Removes the current value in {Session?.Title}, so the default value applies. Asks first; recorded in the run log.";

    private AsyncRelayCommand? _setEnvironmentValueCommand;
    public AsyncRelayCommand SetEnvironmentValueCommand => _setEnvironmentValueCommand ??= new AsyncRelayCommand(
        _ => SetEnvironmentValueAsync(EnvironmentValueInput), _ => CanEditEnvironmentValue && !_isWriting);

    private AsyncRelayCommand? _clearEnvironmentValueCommand;
    public AsyncRelayCommand ClearEnvironmentValueCommand => _clearEnvironmentValueCommand ??= new AsyncRelayCommand(
        _ => SetEnvironmentValueAsync(null),
        _ => CanEditEnvironmentValue && EnvironmentVariable is { HasCurrentValue: true } && !_isWriting);

    private async Task SetEnvironmentValueAsync(string? input)
    {
        if (Session is null || EnvironmentVariable is not { } variable) return;

        string? value = null;
        if (input is not null)
        {
            var (normalised, error) = EnvironmentVariableValues.Normalise(variable.Type, input);
            if (error is not null)
            {
                EnvironmentValueError = error;
                return;
            }

            value = normalised;
        }

        var action = value is null
            ? $"Remove the current value of {variable.SchemaName}, so its default applies?"
            : $"Set {variable.SchemaName} to:\n\n{Shorten(value)}";

        if (!await WriteConfirmation.AskAsync(Session, value is null ? "Remove value" : "Set value", action)) return;

        _isWriting = true;
        RaiseEnvironmentValueCommands();

        try
        {
            await Actions.SetEnvironmentValueAsync(variable, value, CancellationToken.None);
            var problems = new List<string>();
            await LoadEnvironmentVariableAsync(problems);
            Status = value is null ? "Value removed - the default now applies." : "Value set.";
        }
        catch (Exception ex)
        {
            Status = "Could not change the value - " + ex.Message;
        }
        finally
        {
            _isWriting = false;
            RaiseEnvironmentValueCommands();
        }

        static string Shorten(string text) => text.Length <= 400 ? text : text[..400] + "…";
    }

    private void RaiseEnvironmentValueCommands()
    {
        OnPropertyChanged(nameof(CanEditEnvironmentValue));
        SetEnvironmentValueCommand.RaiseCanExecuteChanged();
        ClearEnvironmentValueCommand.RaiseCanExecuteChanged();
    }

    // ---------------------------------------------------------------- browse rows

    /// <summary>The table's logical name once its metadata is read; until then the component's name stands in.</summary>
    private string? _tableLogicalName;

    /// <summary>Opens the read-only table data window on this table.</summary>
    public RelayCommand BrowseRowsCommand => _browseRowsCommand ??= new RelayCommand(
        _ => Session?.OpenTableData(_tableLogicalName ?? Item.Name),
        _ => IsTable && Session is not null);
    private RelayCommand? _browseRowsCommand;

    // ---------------------------------------------------------------- row count

    private CancellationTokenSource? _countCts;

    /// <summary>Counts, or - while a count is running - stops it.</summary>
    public AsyncRelayCommand CountRowsCommand => _countRowsCommand ??= new AsyncRelayCommand(_ => CountRowsAsync());
    private AsyncRelayCommand? _countRowsCommand;

    private bool _isCounting;
    public bool IsCounting
    {
        get => _isCounting;
        private set
        {
            if (SetProperty(ref _isCounting, value)) OnPropertyChanged(nameof(CountButtonLabel));
        }
    }

    public string CountButtonLabel => IsCounting ? "Stop counting" : "Count rows";

    private string _rowCountText = string.Empty;
    /// <summary>"36,250,112 rows", or progress while counting.</summary>
    public string RowCountText
    {
        get => _rowCountText;
        private set
        {
            if (!SetProperty(ref _rowCountText, value)) return;
            OnPropertyChanged(nameof(RowCountValue));
            OnPropertyChanged(nameof(RowCountUnit));
        }
    }

    /// <summary>The count alone - "~36,250,112" - for the header, which puts "rows" beneath it.</summary>
    public string RowCountValue => RowCountText switch
    {
        var t when t.EndsWith(" rows", StringComparison.Ordinal) => t[..^5],
        var t when t.EndsWith(" row", StringComparison.Ordinal) => t[..^4],
        var t => t
    };

    /// <summary>"rows" under a count; nothing under "Counting..." or "Count failed".</summary>
    public string RowCountUnit => RowCountText switch
    {
        var t when t.EndsWith(" rows", StringComparison.Ordinal) => "rows",
        var t when t.EndsWith(" row", StringComparison.Ordinal) => "row",
        _ => string.Empty
    };

    private string? _rowCountDetail;
    /// <summary>How the count was reached, and the daily snapshot beside it.</summary>
    public string? RowCountDetail
    {
        get => _rowCountDetail;
        private set => SetProperty(ref _rowCountDetail, value);
    }

    private string? _rowCountWarning;
    /// <summary>Set when the exact count and the snapshot disagree in the way a paging cap would explain.</summary>
    public string? RowCountWarning
    {
        get => _rowCountWarning;
        private set => SetProperty(ref _rowCountWarning, value);
    }

    /// <summary>The page-number paging the count relies on is documented as capped here.</summary>
    private const long SimplePagingLimit = 50_000;

    private RowCountSnapshot? _snapshot;

    /// <summary>
    /// Dataverse's stored count, shown as soon as the window opens: instant, but refreshed about
    /// daily, so it stands until an exact count replaces it.
    /// </summary>
    private async Task LoadRowCountSnapshotAsync()
    {
        try
        {
            _snapshot = await _client.GetRowCountSnapshotAsync(Item.ObjectId, CancellationToken.None);
        }
        catch
        {
            _snapshot = null;
        }

        // An exact count made meanwhile is the better answer; leave it alone.
        if (IsCounting || RowCountDetail?.StartsWith("Exact", StringComparison.Ordinal) == true) return;

        if (_snapshot is { } s)
        {
            RowCountText = $"~{s.Rows:N0} rows";
            RowCountDetail = StoredCountDescription(s) + " Count rows gives an exact, current number.";
        }
    }

    private static string StoredCountDescription(RowCountSnapshot snapshot) =>
        snapshot.LastUpdated is { } at
            ? $"Dataverse's stored count, last refreshed {at.ToLocalTime():yyyy-MM-dd HH:mm}."
            : "Dataverse's stored count, refreshed about daily.";

    private async Task CountRowsAsync()
    {
        if (IsCounting)
        {
            if (_countCts is { } running) await running.CancelAsync();
            return;
        }

        var cts = _countCts = new CancellationTokenSource();
        IsCounting = true;
        RowCountWarning = null;
        RowCountText = "Counting…";

        try
        {
            var progress = new Progress<string>(text => RowCountText = text);
            var result = await _client.CountRowsAsync(Item.ObjectId, _snapshot?.Rows, progress, cts.Token);

            RowCountText = result.Rows == 1 ? "1 row" : $"{result.Rows:N0} rows";
            RowCountDetail =
                $"Exact count by {result.Method}, {result.Requests} request(s) in {result.Elapsed.TotalSeconds:0.0} s." +
                (_snapshot is { } s ? $" {StoredCountDescription(s)} It said {s.Rows:N0}." : string.Empty);

            if (result.Rows == SimplePagingLimit && _snapshot?.Rows > SimplePagingLimit)
            {
                RowCountWarning =
                    $"Counted exactly {SimplePagingLimit:N0}, but Dataverse's stored count says {_snapshot.Rows:N0}. " +
                    "Dataverse can cap page-number paging at 50,000 rows, so the table is probably larger than counted.";
            }
        }
        catch (OperationCanceledException)
        {
            ShowStoredCount("Count stopped", " The exact count was stopped.");
        }
        catch (Exception ex)
        {
            ShowStoredCount("Count failed", string.Empty);
            RowCountWarning = "The exact count failed: " + ex.Message;
        }
        finally
        {
            IsCounting = false;
            cts.Dispose();
            if (ReferenceEquals(_countCts, cts)) _countCts = null;
        }
    }

    /// <summary>
    /// Back to the stored count after an exact count that did not finish - or, without one,
    /// <paramref name="withoutSnapshot"/>. <paramref name="note"/> follows the stored count's description.
    /// </summary>
    private void ShowStoredCount(string withoutSnapshot, string note)
    {
        RowCountText = _snapshot is { } s ? $"~{s.Rows:N0} rows" : withoutSnapshot;
        RowCountDetail = _snapshot is { } t ? StoredCountDescription(t) + note : null;
    }

    // ---------------------------------------------------------------- run history and trace log

    // The category code is what to go by; the labels cover items loaded from a cache written
    // before the code was kept. Dataverse labels category 5 "Modern Flow" and 0 "Workflow".
    public bool IsCloudFlow => Kind == ObjectKind.CloudFlow;

    public bool IsClassicWorkflow => Kind == ObjectKind.ClassicWorkflow;

    /// <summary>Cloud flows have runs, classic workflows have system jobs; both land in one tab.</summary>
    public bool HasRunHistory => IsCloudFlow || IsClassicWorkflow;

    /// <summary>A plug-in assembly, plug-in type or registration step - anything the trace log can name.</summary>
    public bool HasTraceLog => Item.ComponentType is 90 or 91 or 92;

    /// <summary>The Power Platform environment id, for Power Automate run links. Null where unknown.</summary>
    private readonly string? _environmentId;

    public ObservableCollection<ProcessRun> Runs { get; } = new();

    private System.Windows.Data.ListCollectionView? _runsView;
    /// <summary>The runs as the grid shows them: every one, or only those that failed.</summary>
    public System.Windows.Data.ListCollectionView RunsView => _runsView ??= new System.Windows.Data.ListCollectionView(Runs)
    {
        Filter = r => !FailedRunsOnly || r is ProcessRun { Outcome: RunOutcome.Failed }
    };

    private bool _failedRunsOnly;
    public bool FailedRunsOnly
    {
        get => _failedRunsOnly;
        set
        {
            if (SetProperty(ref _failedRunsOnly, value)) RunsView.Refresh();
        }
    }

    public int FailedRunCount => Runs.Count(r => r.Outcome == RunOutcome.Failed);

    private int _dataverseRunCount = DataverseClient.MaxRunHistory;
    /// <summary>
    /// How many runs - or system jobs - to read from Dataverse. Each details window starts at the
    /// default; a change is kept until the window closes.
    /// </summary>
    public int DataverseRunCount
    {
        get => _dataverseRunCount;
        set => SetProperty(ref _dataverseRunCount, Math.Clamp(value, 1, DataverseClient.RunHistoryLimit));
    }

    private int _liveRunCount = PowerAutomate.PowerAutomateClient.DefaultRunCount;
    /// <summary>How many runs to read from Power Automate's live list, for a cloud flow. Starts at the default too.</summary>
    public int LiveRunCount
    {
        get => _liveRunCount;
        set => SetProperty(ref _liveRunCount, Math.Clamp(value, 1, PowerAutomate.PowerAutomateClient.RunCountLimit));
    }

    private AsyncRelayCommand? _reloadRunsCommand;
    /// <summary>Reads the run history again, at the counts now asked for, leaving the other tabs as they are.</summary>
    public AsyncRelayCommand ReloadRunsCommand => _reloadRunsCommand ??= new AsyncRelayCommand(
        _ => ReloadRunsAsync(), _ => HasRunHistory && !IsBusy);

    private async Task ReloadRunsAsync()
    {
        if (IsBusy || _detached) return;

        IsBusy = true;
        try
        {
            // Whatever goes wrong is said in RunsStatus, beside the list.
            await LoadRunsAsync(new List<string>());
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>Opens a run - the one passed, else the selected one - in Power Automate.</summary>
    public RelayCommand OpenRunCommand => _openRunCommand ??= new RelayCommand(
        p => OpenUrl((p as ProcessRun ?? SelectedRun)?.PortalUrl),
        p => (p as ProcessRun ?? SelectedRun)?.PortalUrl is not null);
    private RelayCommand? _openRunCommand;

    public ObservableCollection<PluginTraceEntry> TraceEntries { get; } = new();

    private ProcessRun? _selectedRun;
    public ProcessRun? SelectedRun
    {
        get => _selectedRun;
        set
        {
            if (!SetProperty(ref _selectedRun, value)) return;
            OpenRunCommand.RaiseCanExecuteChanged();
            ShowRunOnDiagramCommand.RaiseCanExecuteChanged();
            FailedStepsRead = LoadFailedStepsAsync(value);
        }
    }

    /// <summary>The read of the selected run's failed steps, for tests to wait on.</summary>
    internal Task FailedStepsRead { get; private set; } = Task.CompletedTask;

    /// <summary>Failed runs read step by step, by run name: a finished run's steps do not change.</summary>
    private readonly Dictionary<string, FlowRunDetail> _failedRunDetails = new(StringComparer.Ordinal);

    /// <summary>Each failed run's failed steps, with what their outputs say, by run name.</summary>
    private readonly Dictionary<string, IReadOnlyList<FlowActionResult>> _failedRunSteps = new(StringComparer.Ordinal);
    private CancellationTokenSource? _failedStepsCts;

    /// <summary>Long enough that arrowing down the run list reads only the run it stops on.</summary>
    private static readonly TimeSpan FailedStepsDelay = TimeSpan.FromMilliseconds(300);

    /// <summary>A failed cloud flow run is selected: which of its steps failed, and why, is worth reading.</summary>
    public bool ShowsFailedSteps => IsCloudFlow && SelectedRun is { Outcome: RunOutcome.Failed };

    private IReadOnlyList<FlowActionResult> _failedSteps = [];
    /// <summary>The selected run's steps that failed of themselves - the cause behind "An action failed".</summary>
    public IReadOnlyList<FlowActionResult> FailedSteps
    {
        get => _failedSteps;
        private set => SetProperty(ref _failedSteps, value);
    }

    private string _failedStepsStatus = string.Empty;
    /// <summary>While the steps are read, or why they could not be.</summary>
    public string FailedStepsStatus
    {
        get => _failedStepsStatus;
        private set => SetProperty(ref _failedStepsStatus, value);
    }

    /// <summary>
    /// Reads the selected failed run from Power Automate - the run record says only that an action
    /// failed - and shows the steps that failed. The same read draws the run on the diagram.
    /// </summary>
    private async Task LoadFailedStepsAsync(ProcessRun? run)
    {
        var previous = _failedStepsCts;
        _failedStepsCts = null;
        previous?.Cancel();
        previous?.Dispose();
        FailedSteps = [];
        FailedStepsStatus = string.Empty;
        OnPropertyChanged(nameof(ShowsFailedSteps));

        if (_detached || !ShowsFailedSteps || run is null) return;

        if (_failedRunSteps.TryGetValue(run.Name, out var known))
        {
            ShowFailedSteps(known);
            return;
        }

        if (string.IsNullOrWhiteSpace(_environmentId))
        {
            FailedStepsStatus = "Which step failed cannot be read: the environment's Power Platform id is unknown.";
            return;
        }

        // The token is taken now: a newer selection disposes the source.
        _failedStepsCts = new CancellationTokenSource();
        var token = _failedStepsCts.Token;
        FailedStepsStatus = "Reading which step failed from Power Automate…";

        try
        {
            await Task.Delay(FailedStepsDelay, token);

            _powerAutomate ??= _client.CreatePowerAutomateClient();
            var flowId = run.FlowId ?? Item.WorkflowIdUnique?.ToString() ?? Item.ObjectId.ToString();
            var detail = await _powerAutomate.GetRunAsync(_environmentId, flowId, run.Name, token);
            _failedRunDetails[run.Name] = detail;

            var steps = await PowerAutomate.FailedStepReader.ExplainAsync(_powerAutomate, detail.FailedSteps, token);
            _failedRunSteps[run.Name] = steps;
            if (!token.IsCancellationRequested) ShowFailedSteps(steps);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Another run was selected.
        }
        catch (Exception ex)
        {
            if (!token.IsCancellationRequested) FailedStepsStatus = "Could not read which step failed - " + ex.Message;
        }
    }

    private void ShowFailedSteps(IReadOnlyList<FlowActionResult> steps)
    {
        FailedSteps = steps;
        FailedStepsStatus = steps.Count == 0 ? "Power Automate names no failed step for this run." : string.Empty;
    }

    private PluginTraceEntry? _selectedTrace;
    public PluginTraceEntry? SelectedTrace
    {
        get => _selectedTrace;
        set => SetProperty(ref _selectedTrace, value);
    }

    private string _runsStatus = string.Empty;
    /// <summary>Why the run list is empty, or what it covers.</summary>
    public string RunsStatus
    {
        get => _runsStatus;
        private set => SetProperty(ref _runsStatus, value);
    }

    private string _traceStatus = string.Empty;
    /// <summary>The organization's trace setting, and why the list may be short or empty.</summary>
    public string TraceStatus
    {
        get => _traceStatus;
        private set => SetProperty(ref _traceStatus, value);
    }

    private bool _isTraceOff;
    /// <summary>Tracing is switched off for the organization, so nothing new is being written.</summary>
    public bool IsTraceOff
    {
        get => _isTraceOff;
        private set => SetProperty(ref _isTraceOff, value);
    }

    /// <summary>Set when either source came back at the count asked for, so older runs were left out.</summary>
    private bool _runsCapped;

    public string RunsTabCount => _runsCapped ? $"{Runs.Count}+" : $"{Runs.Count}";

    public string TraceTabCount =>
        TraceEntries.Count >= DataverseClient.MaxRunHistory ? $"{TraceEntries.Count}+" : $"{TraceEntries.Count}";

    private async Task LoadRunsAsync(List<string> problems)
    {
        Runs.Clear();
        SelectedRun = null;
        _runsCapped = false;
        var dataverseFailed = false;

        try
        {
            var runs = IsCloudFlow
                ? await _client.GetCloudFlowRunsAsync(Item.ObjectId, DataverseRunCount, CancellationToken.None)
                : await _client.GetClassicWorkflowRunsAsync(Item.ObjectId, DataverseRunCount, CancellationToken.None);
            _runsCapped = runs.Count >= DataverseRunCount;

            foreach (var run in runs)
            {
                // The run's own record of the flow id is what Power Automate addresses it by; the
                // solution-independent id and then the workflow id stand in where it is missing.
                if (IsCloudFlow)
                {
                    run.PortalUrl = MakerPortalLinkBuilder.BuildFlowRunUrl(
                        _environmentId,
                        run.FlowId ?? Item.WorkflowIdUnique?.ToString() ?? Item.ObjectId.ToString(),
                        run.Name,
                        _client.Cloud);
                }

                Runs.Add(run);
            }
            SelectedRun = Runs.FirstOrDefault(r => r.Outcome == RunOutcome.Failed) ?? Runs.FirstOrDefault();

            var failed = Runs.Count(r => r.Outcome == RunOutcome.Failed);
            RunsStatus = Runs.Count == 0 ? NoRunsStatus() : $"Latest {Runs.Count} run(s), {failed} failed.";
        }
        catch (Exception ex)
        {
            RunsStatus = "Could not read the run history - " + ex.Message;
            problems.Add("runs: " + ex.Message);
            dataverseFailed = true;
        }
        finally
        {
            OnPropertyChanged(nameof(RunsTabCount));
        }

        // Dataverse records a run once it is done, and not at once: runs in progress, and ones that
        // have just finished or been cancelled, come from Power Automate's live list.
        if (IsCloudFlow) await MergeLiveRunsAsync(dataverseFailed);
    }

    private string NoRunsStatus() => IsCloudFlow
        ? "No runs recorded in Dataverse. Cloud flow run history is kept for 28 days by default, " +
          "and only while flow run history in Dataverse is turned on for the environment."
        : "No system jobs found for this workflow. Completed jobs may have been cleaned up.";

    private async Task MergeLiveRunsAsync(bool dataverseFailed)
    {
        var dataverseStatus = RunsStatus;

        if (string.IsNullOrWhiteSpace(_environmentId))
        {
            RunsStatus = dataverseStatus + " Runs in progress cannot be shown: the environment's Power Platform id is unknown.";
            return;
        }

        var flowId = Runs.FirstOrDefault(r => r.FlowId is not null)?.FlowId
                     ?? Item.WorkflowIdUnique?.ToString()
                     ?? Item.ObjectId.ToString();

        try
        {
            _powerAutomate ??= _client.CreatePowerAutomateClient();
            var live = await _powerAutomate.GetRunsAsync(_environmentId, flowId, LiveRunCount, CancellationToken.None);
            _runsCapped |= live.Count >= LiveRunCount;

            var merged = RunHistoryMerge.Merge(Runs.ToList(), live);
            var selectedName = SelectedRun?.Name;

            Runs.Clear();
            foreach (var run in merged.Runs)
            {
                run.PortalUrl = MakerPortalLinkBuilder.BuildFlowRunUrl(_environmentId, run.FlowId ?? flowId, run.Name, _client.Cloud);
                Runs.Add(run);
            }

            SelectedRun = Runs.FirstOrDefault(r => r.Name == selectedName)
                          ?? Runs.FirstOrDefault(r => r.Outcome == RunOutcome.Failed)
                          ?? Runs.FirstOrDefault();

            RunsStatus = LiveRunsSummary(merged, dataverseFailed);
        }
        catch (Exception ex)
        {
            RunsStatus = dataverseStatus + " Runs in progress, or finished in the last few minutes, may be missing: " +
                         "Power Automate's live list could not be read - " + ex.Message;
        }
        finally
        {
            OnPropertyChanged(nameof(RunsTabCount));
        }
    }

    /// <summary>"Latest 50 runs, 2 failed. 1 running and 1 cancelled run are not in Dataverse yet - shown live."</summary>
    private static string LiveRunsSummary(RunHistoryMerge.Result merged, bool dataverseFailed)
    {
        if (merged.Runs.Count == 0)
        {
            return "No runs in Dataverse or in Power Automate. Run history is kept for about 28 days.";
        }

        var failed = merged.Runs.Count(r => r.Outcome == RunOutcome.Failed);
        var text = $"Latest {merged.Runs.Count} run(s), {failed} failed.";

        if (merged.LiveOnly > 0)
        {
            var live = merged.Runs.Where(r => r.IsLiveOnly)
                .GroupBy(r => r.Status.ToLowerInvariant())
                .Select(g => $"{g.Count()} {g.Key}");
            text += $" {string.Join(", ", live)} not in Dataverse yet - shown live from Power Automate.";
        }

        if (merged.Updated > 0)
        {
            text += $" {merged.Updated} run(s) have moved on since Dataverse's copy and show their live status.";
        }

        if (dataverseFailed) text += " Dataverse's run history could not be read, so these come from Power Automate alone.";

        return text;
    }

    private async Task LoadTraceLogAsync(List<string> problems)
    {
        TraceEntries.Clear();
        SelectedTrace = null;

        PluginTraceSetting? setting = null;
        try
        {
            setting = await _client.GetPluginTraceSettingAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            Services.Log.Warn("Plug-in trace setting could not be read", ex);
            // Reading the setting is a courtesy; the log itself is what matters.
        }

        IsTraceOff = setting == PluginTraceSetting.Off;

        try
        {
            foreach (var entry in await _client.GetPluginTraceLogAsync(Item.ObjectId, Item.ComponentType, CancellationToken.None)
                                  ?? Array.Empty<PluginTraceEntry>())
            {
                TraceEntries.Add(entry);
            }

            SelectedTrace = TraceEntries.FirstOrDefault(t => t.HasException) ?? TraceEntries.FirstOrDefault();

            var settingNote = setting switch
            {
                PluginTraceSetting.Off => "Plug-in tracing is off in this environment, so no new entries are being written. " +
                                          "Turn it on under Settings > Administration > System settings > Customization.",
                PluginTraceSetting.Exception => "Tracing is set to exceptions only, so successful runs are not logged.",
                PluginTraceSetting.All => "Tracing is on for all executions.",
                _ => null
            };

            var exceptions = TraceEntries.Count(t => t.HasException);
            var entries = TraceEntries.Count == 1 ? "entry" : "entries";
            var found = TraceEntries.Count == 0
                ? "No trace log entries for this plug-in."
                : $"Latest {TraceEntries.Count} {entries}, {exceptions} with an exception.";

            TraceStatus = settingNote is null ? found : $"{found} {settingNote}";
        }
        catch (Exception ex)
        {
            TraceStatus = "Could not read the plug-in trace log - " + ex.Message;
            problems.Add("trace log: " + ex.Message);
        }
        finally
        {
            OnPropertyChanged(nameof(TraceTabCount));
        }
    }

    /// <summary>"3 · 3" - solutions, then layers.</summary>
    public string SolutionsTabCount => LayersSupported
        ? $"{Solutions.Count:N0} · {Layers.Count:N0}"
        : $"{Solutions.Count:N0}";

    public int DependencyCount => Dependents.Count + Required.Count;

    public int ComponentCount => ChildGroups.Sum(g => g.Count);

    private void CopyId()
    {
        var id = Item.ObjectId.ToString();

        Status = ClipboardText.TryCopy(id, out var failure)
            ? $"Copied object id: {id}"
            : $"Could not copy the object id - the clipboard is held by another application ({failure}).";
    }

    public SolutionComponentItem Item { get; }

    public RelayCommand OpenLinkCommand { get; }
    public AsyncRelayCommand RefreshCommand { get; }
    public RelayCommand ViewLayerChangesCommand { get; }
    public RelayCommand CopyPropertyCommand { get; }

    /// <summary>Copies one option's value - the number a query, a script or a flow needs.</summary>
    public RelayCommand CopyOptionCommand { get; }

    public RelayCommand CopyOptionLabelCommand { get; }

    /// <summary>Copies every option of the selected choice column as a tab-separated table.</summary>
    public RelayCommand CopyOptionsCommand { get; }

    public ObservableCollection<ContainingSolution> Solutions { get; } = new();
    public ObservableCollection<DependencyRef> Dependents { get; } = new();

    private RelayCommand? _openDependencyCommand;
    /// <summary>A dependency opens in its own details window - one in the loaded list, or one found outside it.</summary>
    public RelayCommand OpenDependencyCommand => _openDependencyCommand ??= new RelayCommand(
        p => { if (p is DependencyRef { OpenTarget: { } item }) Session?.OpenDetails(item); },
        p => Session is not null && p is DependencyRef { OpenTarget: not null });
    public ObservableCollection<DependencyRef> Required { get; } = new();
    public ObservableCollection<ComponentLayer> Layers { get; } = new();

    /// <summary>What the table owns, one group per kind. Empty for anything that is not a table.</summary>
    public ObservableCollection<TableChildGroup> ChildGroups { get; } = new();

    /// <summary>The selected group's children, after the filter box.</summary>
    public ObservableCollection<TableChild> Children { get; } = new();

    /// <summary>Every property of the selected child, fetched the first time it is selected.</summary>
    public ObservableCollection<ComponentProperty> ChildProperties { get; } = new();

    /// <summary>The selected child's options, when it is a choice, status, state or yes/no column.</summary>
    public ObservableCollection<ChoiceOption> ChildOptions { get; } = new();

    /// <summary>
    /// <see cref="ChildOptions"/> as the grid shows them - a status column's options grouped under
    /// the state each one belongs to, since which statuses go with which state is the question.
    /// </summary>
    public System.Windows.Data.ListCollectionView ChildOptionsView { get; }

    public bool HasChildOptions => ChildOptions.Count > 0;

    /// <summary>A state column's options list the statuses that belong to each state.</summary>
    public bool ChildOptionsAreStates => ChoiceOptionList.AreStates(ChildOptions);

    public bool ChildOptionsAreStatuses => ChoiceOptionList.AreStatuses(ChildOptions);

    /// <summary>Few options are given a description; the column only shows when one has.</summary>
    public bool ChildOptionsHaveDescriptions => ChildOptions.Any(o => o.Description is not null);

    private bool _preferAllProperties;

    /// <summary>
    /// The options table is shown in place of the property rows for a choice column; this flips
    /// it back. The choice is kept while moving between columns, as the filter box is.
    /// </summary>
    public bool ShowAllProperties
    {
        get => _preferAllProperties;
        set
        {
            if (!SetProperty(ref _preferAllProperties, value)) return;

            OnPropertyChanged(nameof(ShowOptionsList));
            OnPropertyChanged(nameof(IsOptionsListVisible));
        }
    }

    /// <summary>The other half of the Options / All properties switch, for its second button.</summary>
    public bool ShowOptionsList
    {
        get => !_preferAllProperties;
        set => ShowAllProperties = !value;
    }

    public bool IsOptionsListVisible => HasChildOptions && !_preferAllProperties;

    /// <summary>Only a table has child components; every other type hides the whole section.</summary>
    public bool IsTable => Item.ComponentType == TableComponentType;

    private ComponentLayer? _selectedLayer;
    public ComponentLayer? SelectedLayer
    {
        get => _selectedLayer;
        set
        {
            if (SetProperty(ref _selectedLayer, value)) ViewLayerChangesCommand.RaiseCanExecuteChanged();
        }
    }

    private TableChildGroup? _selectedChildGroup;
    public TableChildGroup? SelectedChildGroup
    {
        get => _selectedChildGroup;
        set
        {
            if (SetProperty(ref _selectedChildGroup, value)) ApplyChildFilter();
        }
    }

    private string _childFilter = string.Empty;
    /// <summary>Narrows the selected group - a table with 400 columns needs it.</summary>
    public string ChildFilter
    {
        get => _childFilter;
        set
        {
            if (SetProperty(ref _childFilter, value)) ApplyChildFilter();
        }
    }

    private TableChild? _selectedChild;
    public TableChild? SelectedChild
    {
        get => _selectedChild;
        set
        {
            if (SetProperty(ref _selectedChild, value)) _ = ShowChildPropertiesAsync(value);
        }
    }

    private bool _isLoadingProperties;
    public bool IsLoadingProperties
    {
        get => _isLoadingProperties;
        private set => SetProperty(ref _isLoadingProperties, value);
    }

    private string _childStatus = "Select a component to see its properties.";
    /// <summary>Stands in for the property grid whenever there is nothing in it.</summary>
    public string ChildStatus
    {
        get => _childStatus;
        private set => SetProperty(ref _childStatus, value);
    }

    private bool _layersSupported = true;
    /// <summary>False when this object's type has no known mapping into the layers API - the
    /// section is hidden rather than shown empty, which would read as "no unmanaged layer".</summary>
    public bool LayersSupported
    {
        get => _layersSupported;
        private set
        {
            if (SetProperty(ref _layersSupported, value)) OnPropertyChanged(nameof(SolutionsTabCount));
        }
    }

    private bool _hasUnmanagedLayer;
    public bool HasUnmanagedLayer
    {
        get => _hasUnmanagedLayer;
        private set => SetProperty(ref _hasUnmanagedLayer, value);
    }

    /// <summary>The tab this window was opened from - its environment's name, type and colour.</summary>
    public EnvironmentSessionViewModel? Session { get; }

    public bool HasSession => Session is not null;

    /// <summary>"Get report — Process · ECT-PreProd": the environment, so windows from different ones tell apart.</summary>
    public string Title => Session is { } session
        ? $"{Item.PrimaryLabel} — {Item.ComponentTypeName} · {session.Title}"
        : $"{Item.PrimaryLabel} — {Item.ComponentTypeName}";

    /// <summary>Stops following the tab, so a closed window is not kept alive by the tab it came from.</summary>
    public void Detach()
    {
        _detached = true;
        if (Session is not null) Session.PropertyChanged -= OnSessionChanged;

        // A row count can be many requests; nobody is left to read the answer.
        _countCts?.Cancel();
        _failedStepsCts?.Cancel();
        FlowDiagram?.Detach();
    }

    /// <summary>Detaches, and lets go of the row count's source and the flow diagram's.</summary>
    public void Dispose()
    {
        Detach();
        _countCts?.Dispose();
        _countCts = null;
        _failedStepsCts?.Dispose();
        _failedStepsCts = null;
        FlowDiagram?.Dispose();
        Telemetry?.Dispose();
    }

    private void OnSessionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EnvironmentSessionViewModel.Title)) OnPropertyChanged(nameof(Title));
    }

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;

            OnPropertyChanged(nameof(StatusText));
            RefreshCommand?.RaiseCanExecuteChanged();
            _reloadRunsCommand?.RaiseCanExecuteChanged();
        }
    }

    /// <summary>Set when the window closes, so work still in flight stops at its next step.</summary>
    private bool _detached;

    private string _status = string.Empty;
    public string Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(StatusText));
        }
    }

    public async Task LoadAsync()
    {
        // The first load is started directly rather than through RefreshCommand, so the command's
        // own guard does not cover it: a second load running alongside would clear the lists and
        // then both would fill them, listing every solution, dependency and layer twice.
        if (IsBusy || _detached) return;

        IsBusy = true;
        Status = "Loading…";

        var problems = new List<string>();

        try
        {
            Solutions.Clear();
            Dependents.Clear();
            Required.Clear();
            Layers.Clear();
            ClearChildComponents();

            // Each is useful on its own, so one failing must not hide the others.
            await LoadSolutionsAsync(problems);
            await LoadDependenciesAsync(problems);

            // The stored count is one quick request, so it shows before the child components load.
            if (_detached) return;
            if (IsTable)
            {
                await LoadRowCountSnapshotAsync();
                await LoadChildComponentsAsync(problems);
            }
            if (_detached) return;
            await LoadKindTabsAsync(problems);

            if (_detached) return;
            await ShowRunAskedForAsync();

            if (_detached) return;
            await LoadLayersAsync(problems);

            var summary = $"{Solutions.Count} solution(s), {Dependents.Count} dependent, {Required.Count} required";
            if (IsTable) summary += $", {ChildGroups.Sum(g => g.Count)} child component(s)";

            Status = problems.Count == 0
                ? summary + "."
                : "Some details could not be read - " + string.Join("; ", problems);
        }
        catch (Exception ex)
        {
            // Started without anyone awaiting it, so this is the only place it can be reported.
            Services.Log.Error($"Details for {Item.ObjectId} could not be loaded", ex);
            Status = "The details could not be loaded - " + ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>The tabs only some kinds of object have, each read where this one has it.</summary>
    private async Task LoadKindTabsAsync(List<string> problems)
    {
        if (HasRunHistory) await LoadRunsAsync(problems);
        if (HasTraceLog) await LoadTraceLogAsync(problems);
        if (IsEnvironmentVariable) await LoadEnvironmentVariableAsync(problems);
        if (HasSource) await LoadSourceAsync(problems);
        if (SwitchKind is not null) await LoadSwitchStateAsync(problems);
        if (HasConnections) await LoadConnectionsAsync(problems);
        if (HasOverview) await LoadOverviewAsync(problems);
        LoadTelemetryIfShown();
    }

    private async Task LoadSolutionsAsync(List<string> problems)
    {
        try
        {
            foreach (var solution in await _client.GetContainingSolutionsAsync(Item.ObjectId, CancellationToken.None))
            {
                Solutions.Add(solution);
            }
        }
        catch (Exception ex)
        {
            problems.Add("solutions: " + ex.Message);
        }
    }

    private async Task LoadLayersAsync(List<string> problems)
    {
        try
        {
            var layers = await _client.GetComponentLayersAsync(Item.ObjectId, Item.ComponentType, CancellationToken.None);
            LayersSupported = layers is not null;

            if (layers is not null)
            {
                foreach (var layer in layers) Layers.Add(layer);
            }

            HasUnmanagedLayer = Layers.Any(l => l.IsUnmanagedLayer);
        }
        catch (Exception ex)
        {
            problems.Add("layers: " + ex.Message);
        }
    }

    /// <summary>
    /// Both directions, then names: most dependencies point at something already loaded, so a name
    /// is usually free; the rest - a column, a plug-in type in another solution - are looked up in
    /// the environment in one go before any row shows, since a row does not change once listed.
    /// </summary>
    private async Task LoadDependenciesAsync(List<string> problems)
    {
        var dependents = await ReadDependenciesAsync(DependencyDirection.Dependent, problems);
        var required = await ReadDependenciesAsync(DependencyDirection.Required, problems);
        var all = dependents.Concat(required).ToList();

        foreach (var dependency in all)
        {
            if (!_known.TryGetValue(dependency.ObjectId, out var match)) continue;
            dependency.ResolvedName = DependencyRef.NameOf(match);
            dependency.Item = match;
        }

        await NameOutsideDependenciesAsync(all.Where(d => d.Item is null).ToList());

        foreach (var dependency in dependents) Dependents.Add(dependency);
        foreach (var dependency in required) Required.Add(dependency);
    }

    private async Task<IReadOnlyList<DependencyRef>> ReadDependenciesAsync(DependencyDirection direction, List<string> problems)
    {
        try
        {
            return await _client.GetDependenciesAsync(Item.ObjectId, Item.ComponentType, direction, CancellationToken.None);
        }
        catch (Exception ex)
        {
            problems.Add($"{direction.ToString().ToLowerInvariant()} components: {ex.Message}");
            return [];
        }
    }

    /// <summary>Names, and something to open, for dependencies outside the loaded solution. Best effort: those not found keep their id.</summary>
    private async Task NameOutsideDependenciesAsync(IReadOnlyList<DependencyRef> outside)
    {
        if (outside.Count == 0) return;

        try
        {
            var found = (await _client.FindComponentsAsync(outside.Select(d => (d.ObjectId, d.ComponentType)), CancellationToken.None))
                .GroupBy(c => c.ObjectId)
                .ToDictionary(g => g.Key, g => g.First());

            foreach (var dependency in outside)
            {
                if (!found.TryGetValue(dependency.ObjectId, out var component)) continue;
                dependency.ResolvedName = DependencyRef.NameOf(component);
                dependency.Found = component;
            }
        }
        catch (Exception ex)
        {
            Services.Log.Warn("Dependency names could not be read", ex);
        }
    }

    /// <summary>
    /// Reads everything the table owns. The six reads are independent, so they run together and
    /// each is allowed to fail on its own - a tenant that blocks charts should not cost the user
    /// their columns.
    /// </summary>
    private async Task LoadChildComponentsAsync(List<string> problems)
    {
        TableIdentity? table;

        try
        {
            table = await _client.GetTableIdentityAsync(Item.ObjectId, Item.Name, CancellationToken.None);
        }
        catch (Exception ex)
        {
            problems.Add("table metadata: " + ex.Message);
            return;
        }

        if (table is null)
        {
            problems.Add("table metadata: this component could not be matched to a table.");
            return;
        }

        _tableLogicalName = table.LogicalName;

        var columns = _client.GetTableColumnsAsync(table, CancellationToken.None);
        var relationships = _client.GetTableRelationshipsAsync(table, CancellationToken.None);
        var keys = _client.GetTableKeysAsync(table, CancellationToken.None);
        var forms = _client.GetTableFormsAsync(table, CancellationToken.None);
        var views = _client.GetTableViewsAsync(table, CancellationToken.None);
        var charts = _client.GetTableChartsAsync(table, CancellationToken.None);

        var all = new List<TableChild>();
        all.AddRange(await GatherAsync(columns, "columns", problems));
        all.AddRange(await GatherAsync(relationships, "relationships", problems));
        all.AddRange(await GatherAsync(keys, "keys", problems));
        all.AddRange(await GatherAsync(forms, "forms", problems));
        all.AddRange(await GatherAsync(views, "views", problems));
        all.AddRange(await GatherAsync(charts, "charts", problems));

        // Every kind is listed even when it came back empty: "Views 0" is an answer, whereas a
        // missing section only raises the question of whether it was looked for.
        foreach (var kind in Enum.GetValues<TableChildKind>())
        {
            ChildGroups.Add(new TableChildGroup
            {
                Kind = kind,
                Label = GroupLabel(kind),
                Children = all
                    .Where(c => c.Kind == kind)
                    .OrderBy(c => c.PrimaryLabel, StringComparer.CurrentCultureIgnoreCase)
                    .ToList()
            });
        }

        // Opened from a "Columns" or "Views" shortcut: that group, even when it is empty.
        SelectedChildGroup = ChildGroups.FirstOrDefault(g => g.Kind == _preferredGroup)
                             ?? ChildGroups.FirstOrDefault(g => !g.IsEmpty)
                             ?? ChildGroups.FirstOrDefault();
    }

    private static async Task<IReadOnlyList<TableChild>> GatherAsync(
        Task<IReadOnlyList<TableChild>> read,
        string what,
        List<string> problems)
    {
        try
        {
            return await read;
        }
        catch (Exception ex)
        {
            problems.Add($"{what}: {ex.Message}");
            return Array.Empty<TableChild>();
        }
    }

    private static string GroupLabel(TableChildKind kind) => kind switch
    {
        TableChildKind.Column => "Columns",
        TableChildKind.Relationship => "Relationships",
        TableChildKind.Key => "Keys",
        TableChildKind.Form => "Forms",
        TableChildKind.View => "Views",
        TableChildKind.Chart => "Charts",
        _ => "Dashboards"
    };

    private void ClearChildComponents()
    {
        // Nothing may still be in flight against the old list once it is gone.
        _propertyRequest++;

        ChildGroups.Clear();
        Children.Clear();
        ChildProperties.Clear();
        ShowChildOptions([]);

        _selectedChildGroup = null;
        OnPropertyChanged(nameof(SelectedChildGroup));

        _selectedChild = null;
        OnPropertyChanged(nameof(SelectedChild));

        IsLoadingProperties = false;
        ChildStatus = "Select a component to see its properties.";
    }

    private void ApplyChildFilter()
    {
        // Clearing the list makes the grid report a null selection, so the one to restore has to
        // be remembered before that happens.
        var previous = SelectedChild;

        Children.Clear();

        var children = SelectedChildGroup?.Children ?? Array.Empty<TableChild>();
        var terms = ChildFilter.ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var child in children.Where(c => Array.TrueForAll(terms, t => c.FilterIndex.Contains(t, StringComparison.Ordinal))))
        {
            Children.Add(child);
        }

        // Typing in the filter box should not throw away what is already on screen, but a
        // selection the filter has just excluded - or one from another group - has to go.
        if (previous is not null && Children.Contains(previous)) SelectedChild = previous;
        else SelectedChild = Children.Count == 1 ? Children[0] : null;
    }

    /// <summary>
    /// Fills the property grid for one child, from its cache where it has one. A form or view
    /// record carries its whole XML definition, which is why this is not read up front.
    /// </summary>
    private async Task ShowChildPropertiesAsync(TableChild? child)
    {
        var request = ++_propertyRequest;

        ChildProperties.Clear();
        ShowChildOptions([]);

        if (child is null)
        {
            IsLoadingProperties = false;
            ChildStatus = "Select a component to see its properties.";
            return;
        }

        if (child.Details is null)
        {
            IsLoadingProperties = true;
            ChildStatus = "Loading properties…";

            try
            {
                child.Details = await _client.GetChildDetailsAsync(child, CancellationToken.None);
            }
            catch (Exception ex)
            {
                if (request != _propertyRequest) return;

                IsLoadingProperties = false;
                ChildStatus = "Properties could not be read - " + ex.Message;
                return;
            }

            // The user moved on while this was in flight; their current selection owns the grid.
            if (request != _propertyRequest) return;

            IsLoadingProperties = false;
        }

        foreach (var property in child.Details.Properties) ChildProperties.Add(property);
        ShowChildOptions(child.Details.Options);

        ChildStatus = ChildProperties.Count == 0
            ? "Dataverse returned no properties for this component."
            : string.Empty;
    }

    /// <summary>
    /// Puts one property's value on the clipboard. A property is read in order to use it
    /// somewhere else - a query, a ticket, a config file - and the grid is read-only, so a click
    /// is a shorter route than selecting text that cannot be selected.
    /// </summary>
    private void CopyProperty(ComponentProperty? property)
    {
        if (property is null) return;

        Status = ClipboardText.TryCopy(property.Value, out var failure)
            ? $"Copied {property.Name}: {Shorten(property.Value)}"
            : $"Could not copy {property.Name} - the clipboard is held by another application ({failure}).";
    }

    private void ShowChildOptions(IReadOnlyList<ChoiceOption> options)
    {
        ChildOptions.Clear();
        foreach (var option in options) ChildOptions.Add(option);

        ChildOptionsView.GroupDescriptions.Clear();
        if (ChoiceOptionList.AreStatuses(options))
        {
            ChildOptionsView.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription(nameof(ChoiceOption.StateGroup)));
        }

        OnPropertyChanged(nameof(HasChildOptions));
        OnPropertyChanged(nameof(ChildOptionsAreStates));
        OnPropertyChanged(nameof(ChildOptionsAreStatuses));
        OnPropertyChanged(nameof(ChildOptionsHaveDescriptions));
        OnPropertyChanged(nameof(IsOptionsListVisible));
        CopyOptionsCommand.RaiseCanExecuteChanged();
    }

    private void CopyOption(ChoiceOption? option, bool label)
    {
        if (option is null) return;

        var text = label ? option.Label : option.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var other = label ? $"  ({option.Value})" : $"  ({option.Label})";

        Status = ClipboardText.TryCopy(text, out var failure)
            ? $"Copied {text}" + other
            :$"Could not copy {option.Label} - the clipboard is held by another application ({failure}).";
    }

    /// <summary>
    /// The whole option list as a table with a header row, so it pastes into Excel, a ticket or a
    /// wiki page as rows and columns rather than one long line per option.
    /// </summary>
    private void CopyOptions()
    {
        if (ChildOptions.Count == 0) return;

        var name = SelectedChild?.PrimaryLabel ?? "this column";

        Status = ClipboardText.TryCopy(ChoiceOptionList.ToTabSeparated(ChildOptions), out var failure)
            ? $"Copied {ChildOptions.Count} options of {name} as a table - paste into Excel or a document."
            : $"Could not copy the options of {name} - the clipboard is held by another application ({failure}).";
    }

    /// <summary>A form's XML went to the clipboard whole; the status bar only needs to say so.</summary>
    private static string Shorten(string value)
    {
        var line = value.ReplaceLineEndings(" ");
        return line.Length <= 120 ? line : line[..117] + "…";
    }

    /// <summary>
    /// Opens the diff for one layer. <see cref="Layers"/> runs top of the stack first, so the
    /// layer a given one sits on top of - the "before" side of the diff - is the next row down.
    /// </summary>
    private void ShowLayerChanges(ComponentLayer? layer)
    {
        if (layer is null) return;

        var index = Layers.IndexOf(layer);
        var below = index >= 0 && index + 1 < Layers.Count ? Layers[index + 1] : null;

        new Views.LayerChangesView { DataContext = new LayerChangesViewModel(Item.PrimaryLabel, layer, below) }.Open();
    }

    /// <summary>Opens links in the environment's browser profile - supplied by the tab that opened this window.</summary>
    private readonly Action<string?> _openUrl;

    private void OpenUrl(string? url) => _openUrl(url);

    private static void DefaultOpenUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;

        try
        {
            LinkLauncher.Open(url, null);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "PPObjectSearch", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
