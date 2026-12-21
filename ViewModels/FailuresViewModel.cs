using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using PPObjectSearch.AzureMonitor;
using PPObjectSearch.Core;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Models;
using PPObjectSearch.Services;

namespace PPObjectSearch.ViewModels;

/// <summary>
/// "What is failing here?" Cloud flow runs, classic workflow jobs and plug-in trace entries that
/// ended in error over a period - and, where the environment has an App Insights resource chosen,
/// the failed plug-ins, requests and exceptions its telemetry holds - a summary band with the trend and each source's count, then the
/// failing components, each with its failures grouped by error and its latest ones a click away.
/// </summary>
public sealed class FailuresViewModel : ObservableObject, IDisposable, Ai.IAiSelection
{
    /// <summary>The selected component, for Ask AI's suggestion.</summary>
    public string? SelectedNameForAi => SelectedComponent?.ComponentName;

    private const int ProcessType = 29;
    private const int PluginTypeType = 90;
    private const int PluginStepType = 92;

    /// <summary>How many of the selected component's latest failures are listed.</summary>
    internal const int RecentFailureCount = 8;

    private readonly EnvironmentSessionViewModel _session;
    private readonly Action<SolutionComponentItem, DetailsTab> _openDetails;
    private CancellationTokenSource? _cts;
    private FailureData? _data;
    private FailureData? _shown;
    private DateTimeOffset _from;
    private DateTimeOffset _to;
    private int _stateRequest;

    public FailuresViewModel(EnvironmentSessionViewModel session, Action<SolutionComponentItem, DetailsTab>? openDetails = null)
    {
        _session = session;
        _openDetails = openDetails ?? session.OpenDetails;

        // The pickers hold calendar days; this is today's, in local time. Like a picked day it has
        // no kind: Range gives it today's offset, which a local-kind day from before a clock change
        // would not take.
        var today = DateTimeOffset.UtcNow.ToLocalTime().Date;
        _customFrom = today.AddDays(-7);
        _customTo = today;

        LoadCommand = new AsyncRelayCommand(_ => LoadAsync(), _ => !IsBusy);
        CancelCommand = new RelayCommand(_ => _cts?.Cancel(), _ => IsBusy);
        ExportCsvCommand = new RelayCommand(_ => Export(markdown: false), _ => _shown is { Events.Count: > 0 });
        ExportMarkdownCommand = new RelayCommand(_ => Export(markdown: true), _ => _shown is not null);
        CopyRowsCommand = new RelayCommand(_ => CopyRows(), _ => Components.Count > 0);
        OpenEventCommand = new AsyncRelayCommand(p => OpenEventAsync(p as FailureEvent), p => p is FailureEvent);
        OpenLatestFailedRunCommand = new AsyncRelayCommand(
            _ => OpenEventAsync(SelectedComponent?.Events[0]), _ => SelectedComponent is not null);
        OpenComponentDetailsCommand = new AsyncRelayCommand(
            _ => OpenDetailsAsync(SelectedComponent), _ => SelectedComponent is not null);

        _session.PropertyChanged += OnSessionChanged;
        _session.AppInsightsChanged += OnAppInsightsChanged;
    }

    public string Title => $"Failures — {_session.Title}";

    /// <summary>The tab the window was opened from, for its environment line.</summary>
    public EnvironmentSessionViewModel Session => _session;

    public ObservableCollection<FailureSummaryRow> Components { get; } = new();
    public ObservableCollection<FailureTrendBar> Trend { get; } = new();

    public AsyncRelayCommand LoadCommand { get; }

    /// <summary>Reads the period again - F5, and Retry after a read that failed.</summary>
    public AsyncRelayCommand RefreshCommand => LoadCommand;
    public RelayCommand CopyRowsCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand ExportCsvCommand { get; }
    public RelayCommand ExportMarkdownCommand { get; }
    public AsyncRelayCommand OpenEventCommand { get; }
    public AsyncRelayCommand OpenLatestFailedRunCommand { get; }
    public AsyncRelayCommand OpenComponentDetailsCommand { get; }

    /// <summary>Opens the environment's App Insights picker - offered when none is chosen yet.</summary>
    public RelayCommand ChooseAppInsightsCommand => _session.ChooseAppInsightsCommand;

    // ---------------------------------------------------------------- period

    public IReadOnlyList<string> Periods { get; } = ["Last hour", "Last 24 hours", "Last 7 days", "Last 30 days", "Custom"];

    private string _period = "Last 7 days";
    public string Period
    {
        get => _period;
        set
        {
            if (!SetProperty(ref _period, value)) return;
            OnPropertyChanged(nameof(IsCustom));
            if (!IsCustom) _ = LoadAsync();
        }
    }

    public bool IsCustom => Period == "Custom";

    private DateTime? _customFrom;
    public DateTime? CustomFrom
    {
        get => _customFrom;
        set => SetProperty(ref _customFrom, value);
    }

    private DateTime? _customTo;
    /// <summary>The last day of a custom period, included to its end.</summary>
    public DateTime? CustomTo
    {
        get => _customTo;
        set => SetProperty(ref _customTo, value);
    }

    /// <summary>
    /// The period a choice covers. A custom period runs from the start of its first day to the
    /// end of its last day (or now, if sooner); a missing date falls back to the last seven days.
    /// </summary>
    internal static (DateTimeOffset From, DateTimeOffset To) Range(string period, DateTime? from, DateTime? to, DateTimeOffset now)
    {
        switch (period)
        {
            case "Last hour": return (now.AddHours(-1), now);
            case "Last 24 hours": return (now.AddDays(-1), now);
            case "Last 30 days": return (now.AddDays(-30), now);
            case "Custom": break;
            default: return (now.AddDays(-7), now);
        }

        if (from is { } a && to is { } b && a.Date > b.Date) (from, to) = (b, a);

        var start = from is { } f ? new DateTimeOffset(f.Date, now.Offset) : now.AddDays(-7);
        var end = to is { } t ? new DateTimeOffset(t.Date.AddDays(1), now.Offset) : now;
        if (end > now) end = now;
        if (end < start) (start, end) = (end, start);
        return (start, end);
    }

    // ---------------------------------------------------------------- sources

    // Every source is read each time; the pills only choose which are counted, so turning one
    // back on needs no second read.

    private bool _includeFlows = true;
    public bool IncludeFlows
    {
        get => _includeFlows;
        set
        {
            if (SetProperty(ref _includeFlows, value)) Show();
        }
    }

    private bool _includeClassicWorkflows = true;
    public bool IncludeClassicWorkflows
    {
        get => _includeClassicWorkflows;
        set
        {
            if (SetProperty(ref _includeClassicWorkflows, value)) Show();
        }
    }

    private bool _includePlugins = true;
    public bool IncludePlugins
    {
        get => _includePlugins;
        set
        {
            if (SetProperty(ref _includePlugins, value)) Show();
        }
    }

    private bool _includeAppInsights = true;
    public bool IncludeAppInsights
    {
        get => _includeAppInsights;
        set
        {
            if (SetProperty(ref _includeAppInsights, value)) Show();
        }
    }

    /// <summary>The environment has an App Insights resource chosen, so its pill is offered.</summary>
    public bool HasAppInsights => _session.HasAppInsights;

    /// <summary>"App Insights: contoso-dataverse (Contoso Prod)" for the pill's tooltip.</summary>
    public string AppInsightsToolTip => _session.AppInsightsBinding is { } binding
        ? $"Failed plug-ins, failed requests and exceptions from {binding.Label}"
        : string.Empty;

    /// <summary>Each source's failures in the read, whichever pills are on.</summary>
    public int FlowFailureCount => Count(FailureSource.CloudFlow);
    public int WorkflowFailureCount => Count(FailureSource.ClassicWorkflow);
    public int PluginFailureCount => Count(FailureSource.Plugin);
    public int AppInsightsFailureCount => Count(FailureSource.AppInsights);

    private int Count(FailureSource source) => _data?.Events.Count(e => e.Source == source) ?? 0;

    private HashSet<FailureSource> Sources()
    {
        var sources = new HashSet<FailureSource>();
        if (IncludeFlows) sources.Add(FailureSource.CloudFlow);
        if (IncludeClassicWorkflows) sources.Add(FailureSource.ClassicWorkflow);
        if (IncludePlugins) sources.Add(FailureSource.Plugin);
        if (IncludeAppInsights && HasAppInsights) sources.Add(FailureSource.AppInsights);
        return sources;
    }

    /// <summary>A solution other than the default one is on screen, so failures can be narrowed to it.</summary>
    public bool HasSolution => _session.SelectedSolution is { IsDefaultSolution: false };

    public string SolutionLabel
    {
        get
        {
            if (!HasSolution) return string.Empty;
            return $"Only {(_session.ShowsSeveralSolutions ? _session.ShownSolutionsLabel : _session.SelectedSolution!.DisplayLabel)}";
        }
    }

    private bool _solutionOnly;
    /// <summary>Only the flows, workflows and plug-ins in the solution on screen - read again when changed.</summary>
    public bool SolutionOnly
    {
        get => _solutionOnly;
        set
        {
            if (SetProperty(ref _solutionOnly, value) && _data is not null) _ = LoadAsync();
        }
    }

    private void OnSessionChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(EnvironmentSessionViewModel.SelectedSolution) or nameof(EnvironmentSessionViewModel.ShownSolutions) or null)) return;
        OnPropertyChanged(nameof(HasSolution));
        OnPropertyChanged(nameof(SolutionLabel));
    }

    /// <summary>A resource chosen or removed while the window is open: offer it, and read again with or without it.</summary>
    private void OnAppInsightsChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(HasAppInsights));
        OnPropertyChanged(nameof(AppInsightsToolTip));
        if (_data is not null) _ = LoadAsync();
    }

    private FailureQuery BuildQuery()
    {
        if (!SolutionOnly || !HasSolution) return new FailureQuery();

        var items = _session.AllItems;
        return new FailureQuery
        {
            WorkflowIds = items.Where(i => i.ComponentType == ProcessType).Select(i => i.ObjectId).ToHashSet(),
            PluginTypeNames = items.Where(i => i.ComponentType == PluginTypeType).Select(i => i.Name)
                .ToHashSet(StringComparer.OrdinalIgnoreCase),
            PluginStepIds = items.Where(i => i.ComponentType == PluginStepType).Select(i => i.ObjectId).ToHashSet()
        };
    }

    // ---------------------------------------------------------------- summary

    /// <summary>The failures shown, counting once a plug-in failure both the trace log and App Insights hold.</summary>
    public int TotalFailures => _shown is { } shown ? FailureOverview.Counted(shown) : 0;

    public string TotalLabel => $"failure{(TotalFailures == 1 ? string.Empty : "s")} in {Components.Count:N0} " +
                                $"component{(Components.Count == 1 ? string.Empty : "s")}";

    public string ComponentCountLabel => $"{Components.Count:N0} component{(Components.Count == 1 ? string.Empty : "s")}";

    public bool HasComponents => Components.Count > 0;

    /// <summary>Why the list is empty and what to change - shown in its place: reading, not read, or nothing failed.</summary>
    public string EmptyHeading => this switch
    {
        { IsBusy: true } => "Reading failures…",
        { LoadError.Length: > 0 } => "Failures were not read",
        _ when _data is null => "Not read yet",
        _ when Sources().Count == 0 => "No sources included",
        _ when _unread.Count > 0 => "No failures in what was read",
        _ => "No failures"
    };

    public string EmptyText => this switch
    {
        { IsBusy: true } => _readingText,
        { LoadError.Length: > 0 } => string.Empty,
        _ when _data is null => "Refresh (F5) to read the failures in this period.",
        _ when Sources().Count == 0 => HasAppInsights
            ? "Include flow runs, workflow jobs, plug-ins or App Insights above."
            : "Include flow runs, workflow jobs or plug-ins above.",
        _ when _unread.Count > 0 => PartlyReadText(_read, _unread),
        _ when SolutionOnly && HasSolution =>
            $"Nothing in {(_session.ShowsSeveralSolutions ? _session.ShownSolutionsLabel : _session.SelectedSolution?.DisplayLabel)} failed in this period. Try a longer period, or the whole environment.",
        _ => "Nothing failed in this period. Try a longer period, or include more sources."
    };

    /// <summary>What is being read, under "Reading failures…".</summary>
    private string _readingText = string.Empty;

    /// <summary>The sources the last read reached, and those it could not - for a list left empty by a partial read.</summary>
    private IReadOnlyList<string> _read = [];
    private IReadOnlyList<string> _unread = [];

    private string _loadError = string.Empty;
    /// <summary>Why the last read found nothing at all: every source failed, or the read itself did. Empty otherwise.</summary>
    public string LoadError
    {
        get => _loadError;
        private set
        {
            if (!SetProperty(ref _loadError, value)) return;
            OnPropertyChanged(nameof(EmptyHeading));
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    /// <summary>The sources a read covers, by name, as the empty state says them.</summary>
    internal static IReadOnlyList<string> SourcesFor(bool appInsights) => appInsights
        ? ["cloud flow runs", "system jobs", "the plug-in trace log", "App Insights"]
        : ["cloud flow runs", "system jobs", "the plug-in trace log"];

    /// <summary>
    /// Which of the sources were read and which could not be, from the read's notes: a source that
    /// failed is noted as "cloud flow runs could not be read: why", App Insights as "App Insights (name) could not be read: why".
    /// </summary>
    internal static (IReadOnlyList<string> Read, IReadOnlyList<string> Unread) SplitSources(
        IReadOnlyList<string> sources, IReadOnlyList<string> notes)
    {
        var failed = notes.Where(n => n.Contains(" could not be read", StringComparison.Ordinal)).ToList();
        var unread = sources.Where(source => failed.Exists(n => n.StartsWith(source, StringComparison.OrdinalIgnoreCase))).ToList();
        return (sources.Except(unread).ToList(), unread);
    }

    /// <summary>"Read cloud flow runs and system jobs - nothing failed there. The plug-in trace log could not be read; the note above says why."</summary>
    internal static string PartlyReadText(IReadOnlyList<string> read, IReadOnlyList<string> unread)
    {
        var could = Capitalise(Join(unread));
        return read.Count == 0
            ? $"{could} could not be read; the note above says why."
            : $"Read {Join(read)} - nothing failed there. {could} could not be read; the note above says why.";
    }

    private static string Join(IReadOnlyList<string> items) => items.Count switch
    {
        0 => string.Empty,
        1 => items[0],
        _ => string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1]
    };

    private static string Capitalise(string text) => text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];

    private string _readSummary = string.Empty;
    /// <summary>"Read 1,284 flow runs, 96 system jobs and 116 trace logs (none with an exception) in 6.1 s".</summary>
    public string ReadSummary
    {
        get => _readSummary;
        private set
        {
            if (SetProperty(ref _readSummary, value)) OnPropertyChanged(nameof(StatusLine));
        }
    }

    internal static string Describe(FailureData data, TimeSpan took, bool readAppInsights = false)
    {
        var flows = Plural(data.FlowRunsRead, "flow run");
        var jobs = Plural(data.SystemJobsRead, "system job");
        var traces = $"{Plural(data.TraceLogsRead, "trace log")}{TraceExceptions(data)}";

        var read = readAppInsights
            ? $"{flows}, {jobs}, {traces} and {Plural(data.TelemetryRowsRead, "App Insights row")}"
            : $"{flows}, {jobs} and {traces}";

        return $"Read {read} in {took.TotalSeconds:0.0} s";
    }

    private static string Plural(int count, string word) => $"{count:N0} {word}{(count == 1 ? string.Empty : "s")}";

    /// <summary>
    /// How many of the trace logs held an exception - most entries are plug-ins that ran fine, so
    /// without it a count of trace logs and no plug-in failures reads like a missed read.
    /// </summary>
    private static string TraceExceptions(FailureData data)
    {
        if (data.TraceLogsRead == 0) return string.Empty;

        var exceptions = data.TraceExceptionsRead == 0 ? "none" : data.TraceExceptionsRead.ToString("N0");
        return $" ({exceptions} with an exception)";
    }

    // ---------------------------------------------------------------- the selected component

    public ObservableCollection<FailureErrorGroup> SelectedErrors { get; } = new();
    public ObservableCollection<FailureEvent> RecentFailures { get; } = new();

    private FailureSummaryRow? _selectedComponent;
    public FailureSummaryRow? SelectedComponent
    {
        get => _selectedComponent;
        set
        {
            if (!SetProperty(ref _selectedComponent, value)) return;

            SelectedErrors.Clear();
            RecentFailures.Clear();
            SelectedStateLabel = null;
            OpenProblem = null;

            if (value is not null)
            {
                ShowSelectedFailures(value);
                _ = LoadStateAsync(value);
            }

            StepsRead = ReadFailedStepsAsync(value);

            OnPropertyChanged(nameof(HasSelection));
            OnPropertyChanged(nameof(SelectedRunsLabel));
            OnPropertyChanged(nameof(SelectedErrorsHeading));
            OpenLatestFailedRunCommand.RaiseCanExecuteChanged();
            OpenComponentDetailsCommand.RaiseCanExecuteChanged();
        }
    }

    public bool HasSelection => SelectedComponent is not null;

    private void ShowSelectedFailures(FailureSummaryRow row)
    {
        SelectedErrors.Clear();
        RecentFailures.Clear();
        foreach (var group in FailureOverview.ByError(row.Events)) SelectedErrors.Add(group);
        foreach (var failure in row.Events.Take(RecentFailureCount)) RecentFailures.Add(failure);
        OnPropertyChanged(nameof(SelectedErrorsHeading));
    }

    // ---------------------------------------------------------------- the failed steps behind a flow's failures

    /// <summary>How many of a flow's latest failed runs are read step by step when it is selected.</summary>
    internal const int StepRunsRead = 10;

    /// <summary>Runs read from Power Automate at once.</summary>
    private const int StepReadsAtOnce = 4;

    /// <summary>Each run's failed steps, by run name: a finished run's steps do not change.</summary>
    private readonly ConcurrentDictionary<string, IReadOnlyList<FlowActionResult>> _stepsByRun = new(StringComparer.Ordinal);
    private CancellationTokenSource? _stepsCts;
    private PowerAutomate.PowerAutomateClient? _powerAutomate;

    /// <summary>The read of the selected flow's failed steps, for tests to wait on.</summary>
    internal Task StepsRead { get; private set; } = Task.CompletedTask;

    private string _stepsNote = string.Empty;
    /// <summary>How many of the selected flow's runs were read step by step, or why none could be.</summary>
    public string StepsNote
    {
        get => _stepsNote;
        private set => SetProperty(ref _stepsNote, value);
    }

    /// <summary>
    /// A cloud flow run's own error is nearly always "An action failed". For the selected flow,
    /// reads its latest failed runs from Power Automate and regroups its failures by the step
    /// that failed and why; older runs keep the run's error.
    /// </summary>
    private async Task ReadFailedStepsAsync(FailureSummaryRow? row)
    {
        var previous = _stepsCts;
        _stepsCts = null;
        previous?.Cancel();
        previous?.Dispose();
        StepsNote = string.Empty;

        if (row is not { Source: FailureSource.CloudFlow } || _session.Client is not { } client) return;

        if (string.IsNullOrWhiteSpace(_session.EnvironmentId))
        {
            StepsNote = "Which step failed cannot be read: the environment's Power Platform id is unknown.";
            return;
        }

        var environmentId = _session.EnvironmentId;
        var runs = row.Events.Where(e => !string.IsNullOrWhiteSpace(e.RunName)).Take(StepRunsRead).ToList();
        if (runs.Count == 0) return;

        // The token is taken now: a newer selection disposes the source.
        _stepsCts = new CancellationTokenSource();
        var token = _stepsCts.Token;
        var unread = runs.Where(e => !_stepsByRun.ContainsKey(e.RunName!)).ToList();
        if (unread.Count > 0) StepsNote = $"Reading which step failed in the latest {runs.Count} run(s) from Power Automate…";

        var problems = new ConcurrentBag<string>();
        try
        {
            _powerAutomate ??= client.CreatePowerAutomateClient();
            var powerAutomate = _powerAutomate;

            await Parallel.ForEachAsync(unread, new ParallelOptions { MaxDegreeOfParallelism = StepReadsAtOnce, CancellationToken = token },
                async (failure, ct) =>
                {
                    var flowId = failure.FlowId ?? failure.WorkflowId?.ToString() ?? failure.ComponentKey;
                    try
                    {
                        _stepsByRun[failure.RunName!] = await PowerAutomate.FailedStepReader.ReadAsync(
                            powerAutomate, environmentId, flowId, failure.RunName!, ct).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        problems.Add(ex.Message);
                    }
                });
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }

        if (token.IsCancellationRequested || !ReferenceEquals(SelectedComponent, row)) return;

        var read = 0;
        foreach (var failure in runs)
        {
            if (!_stepsByRun.TryGetValue(failure.RunName!, out var steps)) continue;
            failure.FailedStep = steps.Count > 0 ? steps[0] : null;
            read++;
        }

        ShowSelectedFailures(row);
        StepsNote = StepsNoteFor(read, row.Events.Count, problems);
    }

    /// <summary>"Failed step read for the latest 10 of 142 runs." - and why any could not be.</summary>
    internal static string StepsNoteFor(int read, int failures, IReadOnlyCollection<string> problems)
    {
        var note = read switch
        {
            0 => string.Empty,
            _ when read < failures => $"Failed step read for the latest {read:N0} of {failures:N0} runs.",
            _ when failures == 1 => "Failed step read for the run.",
            _ => $"Failed step read for all {failures:N0} runs.",
        };

        if (problems.Count == 0) return note;

        var why = $"{problems.Count:N0} run(s) could not be read - {problems.First()}";
        return string.IsNullOrEmpty(note) ? why : $"{note} {why}";
    }

    /// <summary>"18 of 212 runs failed · first 2026-09-30 08:02" - or the failures alone where runs are not counted.</summary>
    public string SelectedRunsLabel => SelectedComponent is { } c
        ? $"{FailureCount(c)} · first {c.First.ToLocalTime():yyyy-MM-dd HH:mm}"
        : string.Empty;

    /// <summary>"18 of 212 runs failed", or "3 failures" where runs are not counted.</summary>
    private static string FailureCount(FailureSummaryRow component)
    {
        if (component.Runs is { } runs) return $"{component.Failures:N0} of {runs:N0} runs failed";

        return component.Failures == 1 ? "1 failure" : $"{component.Failures:N0} failures";
    }

    public string SelectedErrorsHeading => $"Grouped by error · {SelectedErrors.Count:N0}";

    private string? _selectedStateLabel;
    /// <summary>On or Off, Activated or Draft: whether the failing flow or workflow is still switched on.</summary>
    public string? SelectedStateLabel
    {
        get => _selectedStateLabel;
        private set
        {
            if (!SetProperty(ref _selectedStateLabel, value)) return;
            OnPropertyChanged(nameof(IsSelectedOn));
        }
    }

    private bool _isSelectedOn;
    public bool IsSelectedOn
    {
        get => _isSelectedOn;
        private set => SetProperty(ref _isSelectedOn, value);
    }

    /// <summary>One read for the state chip; a failure to read just leaves the chip off.</summary>
    private async Task LoadStateAsync(FailureSummaryRow row)
    {
        var request = ++_stateRequest;
        var failure = row.Events[0];
        if (_session.Client is not { } client || failure.WorkflowId is not { } id) return;

        var kind = failure.Source == FailureSource.CloudFlow ? SwitchableKind.CloudFlow : SwitchableKind.Process;
        try
        {
            var states = await client.GetSwitchStatesAsync(kind, [id], CancellationToken.None);
            if (request != _stateRequest || !states.TryGetValue(id, out var on)) return;

            IsSelectedOn = on;
            SelectedStateLabel = on ? Switchable.States(kind).On : Switchable.States(kind).Off;
        }
        catch (Exception ex)
        {
            Log.Warn("The failing component's state could not be read", ex);
        }
    }

    // ---------------------------------------------------------------- state

    private bool _isBusy;
    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (!SetProperty(ref _isBusy, value)) return;
            LoadCommand.RaiseCanExecuteChanged();
            CancelCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(EmptyHeading));
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    private string _status = string.Empty;
    /// <summary>Progress while reading, and anything an action has to say.</summary>
    public string Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value)) OnPropertyChanged(nameof(StatusLine));
        }
    }

    /// <summary>The status bar's left side: what is happening, else what the last read covered.</summary>
    public string StatusLine => string.IsNullOrEmpty(Status) ? ReadSummary : Status;

    private string _notes = string.Empty;
    /// <summary>Sources that could not be read, or were cut short - the warning banner.</summary>
    public string Notes
    {
        get => _notes;
        private set => SetProperty(ref _notes, value);
    }

    // ---------------------------------------------------------------- load

    public async Task LoadAsync()
    {
        if (_session.Client is not { } client) return;

        var superseded = _cts;
        var cts = _cts = new CancellationTokenSource();
        if (superseded is not null) await superseded.CancelAsync();

        var (from, to) = Range(Period, CustomFrom, CustomTo, DateTimeOffset.Now);
        var binding = _session.AppInsightsBinding;
        var sources = SourcesFor(binding is not null);
        _readingText = $"{Capitalise(Join(sources))}, from {from.ToLocalTime():yyyy-MM-dd HH:mm} to {to.ToLocalTime():yyyy-MM-dd HH:mm}.";
        LoadError = string.Empty;
        IsBusy = true;
        var query = BuildQuery();
        var progress = new Progress<string>(message =>
        {
            if (ReferenceEquals(_cts, cts)) Status = message;
        });

        try
        {
            Status = $"Reading failures from {from.ToLocalTime():yyyy-MM-dd HH:mm} to {to.ToLocalTime():yyyy-MM-dd HH:mm}…";
            var clock = Stopwatch.StartNew();
            var data = await client.GetFailuresAsync(from, to, query, progress, cts.Token);
            if (cts.IsCancellationRequested) return;

            if (binding is not null)
            {
                using var azure = client.CreateAzureMonitorClient();
                await AppInsightsFailures.ReadAsync(new TelemetrySource(azure, binding, _session.TelemetryScope), from, to, query, data, progress, cts.Token);
                if (cts.IsCancellationRequested) return;
            }

            _data = data;
            _from = from;
            _to = to;
            (_read, _unread) = SplitSources(sources, data.Notes);

            // Nothing could be read at all: the notes are the reason, said in place of the list.
            var notes = string.Join(Environment.NewLine, data.Notes);
            Notes = _read.Count == 0 ? string.Empty : notes;
            LoadError = _read.Count == 0 ? notes : string.Empty;
            ReadSummary = Describe(data, clock.Elapsed, readAppInsights: binding is not null);
            Status = string.Empty;
            Show();
        }
        catch (OperationCanceledException)
        {
            Status = "Stopped.";
        }
        catch (Exception ex)
        {
            Status = "Could not read the failures - " + ex.Message;
            LoadError = ex.Message;
        }
        finally
        {
            // Only a newer read keeps the flag; a closed window (no source left) clears it too.
            if (_cts is null || ReferenceEquals(_cts, cts)) IsBusy = false;
        }
    }

    /// <summary>The last read, narrowed to the sources that are on: the band, the list and its first row.</summary>
    private void Show()
    {
        if (_data is { } data)
        {
            var shown = _shown = FailureOverview.Only(data, Sources());

            Components.Clear();
            foreach (var row in FailureOverview.ByComponent(shown)) Components.Add(row);

            Trend.Clear();
            foreach (var bar in FailureOverview.Bars(FailureOverview.Trend(shown, _from, _to))) Trend.Add(bar);

            SelectedComponent = Components.FirstOrDefault();
        }

        OnPropertyChanged(nameof(TotalFailures));
        OnPropertyChanged(nameof(TotalLabel));
        OnPropertyChanged(nameof(ComponentCountLabel));
        OnPropertyChanged(nameof(HasComponents));
        OnPropertyChanged(nameof(EmptyHeading));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(FlowFailureCount));
        OnPropertyChanged(nameof(WorkflowFailureCount));
        OnPropertyChanged(nameof(PluginFailureCount));
        OnPropertyChanged(nameof(AppInsightsFailureCount));
        ExportCsvCommand.RaiseCanExecuteChanged();
        ExportMarkdownCommand.RaiseCanExecuteChanged();
        CopyRowsCommand.RaiseCanExecuteChanged();
    }

    // ---------------------------------------------------------------- open

    /// <summary>The loaded row a failure belongs to: its plug-in step or type, or its workflow.</summary>
    private SolutionComponentItem? ItemFor(FailureEvent failure)
    {
        if (failure.Source == FailureSource.AppInsights)
        {
            return failure.IsPlugin
                ? _session.AllItems.FirstOrDefault(i => i.ComponentType == PluginTypeType &&
                                                        string.Equals(i.Name, failure.ComponentKey, StringComparison.OrdinalIgnoreCase))
                : null;
        }

        if (failure.Source == FailureSource.Plugin)
        {
            return (failure.StepId is { } stepId
                       ? _session.AllItems.FirstOrDefault(i => i.ComponentType == PluginStepType && i.ObjectId == stepId)
                       : null)
                   ?? _session.AllItems.FirstOrDefault(i => i.ComponentType == PluginTypeType &&
                                                            string.Equals(i.Name, failure.ComponentKey, StringComparison.OrdinalIgnoreCase));
        }

        return failure.WorkflowId is { } workflowId ? _session.FindLoaded(workflowId) : null;
    }

    /// <summary>
    /// A failure, where it can be seen: a flow's or workflow's runs, a plug-in's trace log or App
    /// Insights tab - or, for a request or exception App Insights holds, its operation in the portal.
    /// </summary>
    private Task OpenEventAsync(FailureEvent? failure) => failure is null
        ? Task.CompletedTask
        : OpenAsync(failure, failure.Source switch
        {
            FailureSource.AppInsights => DetailsTab.Telemetry,
            FailureSource.Plugin => DetailsTab.TraceLog,
            _ => DetailsTab.Runs
        });

    private Task OpenDetailsAsync(FailureSummaryRow? row) =>
        row is null ? Task.CompletedTask : OpenAsync(row.Events[0], DetailsTab.Default);

    private async Task OpenAsync(FailureEvent failure, DetailsTab tab)
    {
        OpenProblem = null;

        var (item, problem) = await FindItemAsync(failure);
        if (item is not null)
        {
            _openDetails(item, tab);
            return;
        }

        if (failure.Source == FailureSource.AppInsights && OpenInPortal(failure)) return;

        Status = problem!;
        OpenProblem = problem;
    }

    /// <summary>
    /// The component a failure belongs to: its row in the loaded list, or else the environment's own
    /// record of it - so a failure can be opened whichever solution the tab has loaded. Otherwise why not.
    /// </summary>
    private async Task<(SolutionComponentItem? Item, string? Problem)> FindItemAsync(FailureEvent failure)
    {
        if (ItemFor(failure) is { } loaded) return (loaded, null);

        var notLoaded = $"{failure.ComponentName} is not in the loaded list, so its details cannot be opened here. " +
                        "Load the default solution to reach every component.";
        // A request or exception App Insights holds belongs to no component to look up.
        var hasComponent = failure.Source != FailureSource.AppInsights || failure.IsPlugin;
        if (!hasComponent || _session.Client is not { } client) return (null, notLoaded);

        Status = $"Finding {failure.ComponentName} in the environment…";
        try
        {
            var found = await client.FindFailureComponentAsync(failure, _cts?.Token ?? CancellationToken.None);
            Status = found is null ? string.Empty : $"{failure.ComponentName} is not in the loaded list, so it was read from the environment.";
            return found is null
                ? (null, $"{failure.ComponentName} could not be found in the environment - it may have been deleted since it failed.")
                : (found, null);
        }
        catch (Exception ex)
        {
            return (null, $"{failure.ComponentName} is not in the loaded list, and could not be read from the environment - {ex.Message}");
        }
    }

    private string? _openProblem;
    /// <summary>Why the selected failure's component could not be opened - shown beside the buttons that tried.</summary>
    public string? OpenProblem
    {
        get => _openProblem;
        private set => SetProperty(ref _openProblem, value);
    }

    /// <summary>An App Insights failure's whole operation, in the resource's Logs in the Azure portal.</summary>
    private bool OpenInPortal(FailureEvent failure)
    {
        if (_session.AppInsightsBinding is not { } binding || _session.Client is not { } client ||
            string.IsNullOrWhiteSpace(failure.OperationId))
        {
            return false;
        }

        _session.OpenUrl(AppInsightsLinks.Logs(client.Cloud.Azure, _session.TenantId, binding.ResourceId,
            AppInsightsLinks.OperationQuery(failure.OperationId), TimeSpan.FromDays(30)));
        Status = $"Opened operation {failure.OperationId} in the Azure portal.";
        return true;
    }

    /// <summary>Lets go of the session when the window closes, and stops any read in progress.</summary>
    public void Detach()
    {
        _session.PropertyChanged -= OnSessionChanged;
        _session.AppInsightsChanged -= OnAppInsightsChanged;
        _cts?.Cancel();
        _stepsCts?.Cancel();
    }

    public void Dispose()
    {
        Detach();
        _cts?.Dispose();
        _cts = null;
        _stepsCts?.Dispose();
        _stepsCts = null;
        _powerAutomate?.Dispose();
        _powerAutomate = null;
    }

    // ---------------------------------------------------------------- export

    /// <summary>The failing components listed, as a table to paste into a spreadsheet.</summary>
    private void CopyRows() => Status = TableText.Copy(
        ["Component", "Source", "Failures", "Runs", "First failed", "Last failed", "Top error"],
        Components.Select(c => (IEnumerable<string?>)
        [
            c.ComponentName, c.SourceLabel, c.Failures.ToString("N0"), c.Runs?.ToString("N0"),
            c.First.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), c.Last.ToLocalTime().ToString("yyyy-MM-dd HH:mm"), c.TopError
        ]).ToList());

    /// <summary>What is on screen: the sources that are on, as read.</summary>
    private void Export(bool markdown)
    {
        if (_shown is not { } data) return;

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = markdown ? "Markdown (*.md)|*.md" : "CSV file (*.csv)|*.csv",
            FileName = $"failures-{_session.Title}.{(markdown ? "md" : "csv")}".Replace(' ', '-')
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            if (markdown)
            {
                File.WriteAllText(dialog.FileName, FailureOverview.ToMarkdown(data, _session.Title, _from, _to));
                Status = $"Exported the overview to {dialog.FileName}.";
            }
            else
            {
                var events = data.Events.OrderByDescending(e => e.When).ToList();
                CsvExporter.WriteLines(dialog.FileName,
                    events.Select(e => CsvExporter.Line(e.When.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"), e.SourceLabel,
                            e.ComponentName, e.ErrorCode, e.ErrorMessage, e.Context, e.Regarding, e.RunName, e.OperationId,
                            e.AlsoInTraceLog ? "yes" : string.Empty))
                        .Prepend(CsvExporter.Line("When", "Kind", "Component", "Error code", "Error", "Context", "Regarding", "Run",
                            "Operation", "Also in trace log")));
                Status = $"Exported {events.Count:N0} failure(s) to {dialog.FileName}.";
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "Could not export - " + ex.Message;
        }
    }
}
