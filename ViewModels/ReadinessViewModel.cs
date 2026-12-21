using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using PPObjectSearch.Core;
using PPObjectSearch.Models;
using PPObjectSearch.Services;

namespace PPObjectSearch.ViewModels;

/// <summary>
/// The readiness check window: pick a solution in the source and a target, and see what would
/// stop the import or stop it working afterwards. It only reads - nothing is written anywhere.
/// </summary>
public sealed class ReadinessViewModel : ObservableObject, IDisposable
{
    private CancellationTokenSource? _cts;

    /// <summary>Stops a check still running when the window closes; nobody is left to read the answer.</summary>
    public void Dispose()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
    }

    /// <param name="source">The environment to start from - the tab it was opened from - when there is one.</param>
    public ReadinessViewModel(IEnumerable<EnvironmentSessionViewModel> sessions, EnvironmentSessionViewModel? source = null)
    {
        Sessions = new ObservableCollection<EnvironmentSessionViewModel>(sessions.Where(s => s.IsConnected));

        RunCommand = new AsyncRelayCommand(_ => RunAsync(), _ => CanRun);
        CancelCommand = new RelayCommand(_ => _cts?.Cancel(), _ => IsRunning);
        ExportCommand = new RelayCommand(_ => Export(), _ => Report is not null);
        CopyRowsCommand = new RelayCommand(_ => CopyRows(), _ => ShownCount > 0);
        ShowAllCommand = new RelayCommand(_ => ShowAll());
        OpenFindingCommand = new RelayCommand(
            p => OpenFinding(p as ReadinessFinding ?? SelectedFinding),
            p => (p as ReadinessFinding ?? SelectedFinding)?.Item is not null);

        _source = (source is not null && Sessions.Contains(source) ? source : null)
                  ?? Sessions.FirstOrDefault(s => s.SelectedSolution is { IsDefaultSolution: false })
                  ?? Sessions.FirstOrDefault();
        _target = Sessions.FirstOrDefault(s => s != _source);
        _solution = _source?.SelectedSolution is { IsDefaultSolution: false } selected ? selected : null;
    }

    public ObservableCollection<EnvironmentSessionViewModel> Sessions { get; }
    public ObservableCollection<ReadinessFinding> Findings { get; } = new();

    private System.Windows.Data.ListCollectionView? _findingsView;
    /// <summary>The findings the severity toggles leave in.</summary>
    public System.Windows.Data.ListCollectionView FindingsView => _findingsView ??= new System.Windows.Data.ListCollectionView(Findings)
    {
        Filter = f => f is ReadinessFinding finding && finding.Severity switch
        {
            ReadinessSeverity.Blocker => ShowBlockers,
            ReadinessSeverity.Warning => ShowWarnings,
            _ => ShowInfo
        }
    };

    private bool _showBlockers = true;
    public bool ShowBlockers
    {
        get => _showBlockers;
        set { if (SetProperty(ref _showBlockers, value)) Refilter(); }
    }

    private bool _showWarnings = true;
    public bool ShowWarnings
    {
        get => _showWarnings;
        set { if (SetProperty(ref _showWarnings, value)) Refilter(); }
    }

    private bool _showInfo = true;
    /// <summary>Show the notes - the findings worth knowing, with nothing to fix.</summary>
    public bool ShowInfo
    {
        get => _showInfo;
        set { if (SetProperty(ref _showInfo, value)) Refilter(); }
    }

    /// <summary>The findings the severity toggles leave in.</summary>
    public int ShownCount => FindingsView.Count;

    /// <summary>"2 warnings and 3 notes" - the findings the toggles hide, by severity; empty when none are.</summary>
    internal string HiddenLabel
    {
        get
        {
            var hidden = new List<string>();
            if (!ShowBlockers && BlockerCount > 0) hidden.Add(Plural(BlockerCount, "blocker"));
            if (!ShowWarnings && WarningCount > 0) hidden.Add(Plural(WarningCount, "warning"));
            if (!ShowInfo && InfoCount > 0) hidden.Add(Plural(InfoCount, "note"));
            return hidden.Count switch
            {
                0 => string.Empty,
                1 => hidden[0],
                _ => string.Join(", ", hidden.Take(hidden.Count - 1)) + " and " + hidden[^1]
            };
        }
    }

    /// <summary>
    /// "3 notes hidden" above the grid while a toggle hides findings and some still show; when it
    /// hides every one, the empty state says so instead.
    /// </summary>
    public string Notice => ShownCount > 0 && HiddenLabel is { Length: > 0 } hidden ? $"{hidden} hidden" : string.Empty;

    public string NoticeAction => "Show them";
    public string NoticeToolTip => "Turn every severity back on";
    public RelayCommand NoticeCommand => ShowAllCommand;

    /// <summary>The severity toggles hide every finding, so the empty state offers to turn them back on.</summary>
    public bool CanClearFilters => ShownCount == 0 && HiddenLabel.Length > 0;
    public RelayCommand ClearFiltersCommand => ShowAllCommand;

    /// <summary>Turns every severity back on.</summary>
    public RelayCommand ShowAllCommand { get; }
    public RelayCommand CopyRowsCommand { get; }

    private void ShowAll()
    {
        _showBlockers = _showWarnings = _showInfo = true;
        OnPropertyChanged(nameof(ShowBlockers));
        OnPropertyChanged(nameof(ShowWarnings));
        OnPropertyChanged(nameof(ShowInfo));
        Refilter();
    }

    private void Refilter()
    {
        FindingsView.Refresh();
        RaiseFindings();
    }

    public int BlockerCount => Findings.Count(f => f.Severity == ReadinessSeverity.Blocker);
    public int WarningCount => Findings.Count(f => f.Severity == ReadinessSeverity.Warning);
    public int InfoCount => Findings.Count(f => f.Severity == ReadinessSeverity.Info);

    /// <summary>The answer to "will it import?", above the grid once a check has finished.</summary>
    public bool HasVerdict => Report is not null && !IsRunning;

    public bool IsReady => BlockerCount == 0;

    /// <summary>"Not ready" or "Ready to import" - in Red or Green.</summary>
    public string Verdict => IsReady ? "Ready to import" : "Not ready";

    public string VerdictBlockers => BlockerCount == 0 ? string.Empty : $" · {Plural(BlockerCount, "blocker")}";
    public string VerdictWarnings => WarningCount == 0 ? string.Empty : $" · {Plural(WarningCount, "warning")}";

    private static string Plural(int n, string word) => $"{n:N0} {word}{(n == 1 ? string.Empty : "s")}";

    public AsyncRelayCommand RunCommand { get; }

    /// <summary>Checks again - F5, and Retry after a check that could not run.</summary>
    public AsyncRelayCommand RefreshCommand => RunCommand;
    public RelayCommand CancelCommand { get; }
    public RelayCommand ExportCommand { get; }
    public RelayCommand OpenFindingCommand { get; }

    private EnvironmentSessionViewModel? _source;
    public EnvironmentSessionViewModel? Source
    {
        get => _source;
        set
        {
            if (!SetProperty(ref _source, value)) return;
            OnPropertyChanged(nameof(Solutions));
            OnPropertyChanged(nameof(EmptyText));
            Solution = value?.SelectedSolution is { IsDefaultSolution: false } selected ? selected : null;
            RunCommand.RaiseCanExecuteChanged();
        }
    }

    private EnvironmentSessionViewModel? _target;
    public EnvironmentSessionViewModel? Target
    {
        get => _target;
        set
        {
            if (!SetProperty(ref _target, value)) return;
            RunCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    /// <summary>The source's solutions, less the default one - "everything" is not something to deploy.</summary>
    public IEnumerable<SolutionInfo> Solutions =>
        Source?.Solutions.Where(s => !s.IsDefaultSolution) ?? Enumerable.Empty<SolutionInfo>();

    private SolutionInfo? _solution;
    public SolutionInfo? Solution
    {
        get => _solution;
        set
        {
            if (!SetProperty(ref _solution, value)) return;
            RunCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    private ReadinessFinding? _selectedFinding;
    public ReadinessFinding? SelectedFinding
    {
        get => _selectedFinding;
        set
        {
            if (SetProperty(ref _selectedFinding, value)) OpenFindingCommand.RaiseCanExecuteChanged();
        }
    }

    private ReadinessReport? _report;
    public ReadinessReport? Report
    {
        get => _report;
        private set
        {
            if (!SetProperty(ref _report, value)) return;
            ExportCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(NotChecked));
            OnPropertyChanged(nameof(HasNotChecked));
            RaiseFindings();
        }
    }

    public string NotChecked => Report is { NotChecked.Count: > 0 } r
        ? "Not checked: " + string.Join(" · ", r.NotChecked)
        : string.Empty;

    public bool HasNotChecked => !string.IsNullOrEmpty(NotChecked);

    private bool _isRunning;
    public bool IsRunning
    {
        get => _isRunning;
        private set
        {
            if (!SetProperty(ref _isRunning, value)) return;
            RunCommand.RaiseCanExecuteChanged();
            CancelCommand.RaiseCanExecuteChanged();
            OnPropertyChanged(nameof(IsBusy));
            RaiseFindings();
        }
    }

    /// <summary>A check is running - the empty state's "reading" look.</summary>
    public bool IsBusy => IsRunning;

    private string _loadError = string.Empty;
    /// <summary>Why the last check could not run; empty when it did, or while checking.</summary>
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

    /// <summary>The last check was stopped before it finished.</summary>
    private bool _stopped;

    /// <summary>What the running check reads, under its heading.</summary>
    private string _checking = string.Empty;

    private string _status = string.Empty;
    public string Status
    {
        get => _status;
        private set
        {
            if (!SetProperty(ref _status, value)) return;
            OnPropertyChanged(nameof(StatusLine));
            OnPropertyChanged(nameof(EmptyHeading));
            OnPropertyChanged(nameof(EmptyText));
        }
    }

    private string _readSummary = string.Empty;
    /// <summary>"Read 214 components of Contoso Core in 6.1 s - 1 blocker, 3 warnings, 8 notes".</summary>
    public string ReadSummary
    {
        get => _readSummary;
        private set
        {
            if (SetProperty(ref _readSummary, value)) OnPropertyChanged(nameof(StatusLine));
        }
    }

    /// <summary>The status bar's left side: what is happening, else what the last check covered.</summary>
    public string StatusLine => string.IsNullOrEmpty(Status) ? ReadSummary : Status;

    // ---------------------------------------------------------------- findings

    public bool HasFindings => Findings.Count > 0;

    /// <summary>No finding showing - none yet, none found, or the toggles hide them - so the empty state takes the grid's place.</summary>
    public bool IsEmpty => ShownCount == 0;

    /// <summary>"12 findings", or "9 of 12 findings" while the toggles hide some.</summary>
    public string FindingCountLabel
    {
        get
        {
            var findings = $"{Findings.Count:N0} finding{(Findings.Count == 1 ? string.Empty : "s")}";
            return ShownCount < Findings.Count ? $"{ShownCount:N0} of {findings}" : findings;
        }
    }

    /// <summary>Why the list is empty and what to change - shown in its place: checking, could not check, hidden, or nothing found.</summary>
    public string EmptyHeading => this switch
    {
        { IsRunning: true } => $"Checking {Solution?.DisplayLabel ?? "the solution"}…",
        { LoadError.Length: > 0 } => "The check did not finish",
        { Report: not null } when ShownCount == 0 && Findings.Count > 0 => "Every finding is hidden",
        { Report: not null } => "Nothing found",
        _ when _stopped => "The check was stopped",
        _ => "Nothing checked yet"
    };

    public string EmptyText => this switch
    {
        { IsRunning: true } => _checking,
        { LoadError.Length: > 0 } => string.Empty,
        { Report: { } report } when ShownCount == 0 && Findings.Count > 0 => $"{HiddenLabel} for {report.Solution} in {report.Target}, hidden by the severity toggles above.",
        { Report: { } report } => $"No blockers, warnings or notes for {report.Solution} in {report.Target}." +
                                   (report.NotChecked.Count > 0 ? " Some checks could not run - see above." : string.Empty),
        _ when _stopped => "Check again to start over.",
        _ => ChooseText()
    };

    private string ChooseText()
    {
        if (Source is null || Target is null || Source == Target) return "Choose the environment the solution comes from and a different one it is going to.";
        return Solution is null
            ? $"Choose a solution in {Source.Title}, then Check."
            : $"Check {Solution.DisplayLabel} from {Source.Title} to {Target.Title} - nothing is written.";
    }

    private void RaiseFindings()
    {
        OnPropertyChanged(nameof(HasFindings));
        OnPropertyChanged(nameof(ShownCount));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(FindingCountLabel));
        OnPropertyChanged(nameof(Notice));
        OnPropertyChanged(nameof(CanClearFilters));
        CopyRowsCommand.RaiseCanExecuteChanged();
        OnPropertyChanged(nameof(EmptyHeading));
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(BlockerCount));
        OnPropertyChanged(nameof(WarningCount));
        OnPropertyChanged(nameof(InfoCount));
        OnPropertyChanged(nameof(HasVerdict));
        OnPropertyChanged(nameof(IsReady));
        OnPropertyChanged(nameof(Verdict));
        OnPropertyChanged(nameof(VerdictBlockers));
        OnPropertyChanged(nameof(VerdictWarnings));
    }

    internal static string Describe(ReadinessReport report, int components, TimeSpan took)
    {
        static string Count(int n, string word) => $"{n:N0} {word}{(n == 1 ? string.Empty : "s")}";

        return $"Read {Count(components, "component")} of {report.Solution} in {took.TotalSeconds:0.0} s - " +
               $"{Count(report.Count(ReadinessSeverity.Blocker), "blocker")}, " +
               $"{Count(report.Count(ReadinessSeverity.Warning), "warning")}, " +
               $"{Count(report.Count(ReadinessSeverity.Info), "note")}";
    }

    private bool CanRun =>
        !IsRunning && Source?.Client is not null && Target?.Client is not null && Source != Target && Solution is not null;

    private async Task RunAsync()
    {
        if (!CanRun) return;

        var source = Source!;
        var target = Target!;
        var solution = Solution!;

        var cts = _cts = new CancellationTokenSource();
        _checking = $"Reading it in {source.Title}, then checking {target.Title} for what it needs - nothing is written.";
        _stopped = false;
        LoadError = string.Empty;
        IsRunning = true;
        Findings.Clear();
        Report = null;

        try
        {
            Status = $"Reading {solution.DisplayLabel} in {source.Title}…";
            var clock = Stopwatch.StartNew();
            var sourceClient = source.Client!;
            var components = await sourceClient.GetSolutionComponentsAsync(solution.SolutionId, ct: cts.Token);

            var check = new ReadinessCheck(
                source.Client!, target.Client!,
                target.Client!.CreatePowerAutomateClient(), target.EnvironmentId);

            var report = await check.RunAsync(solution, components, source.Title, target.Title,
                new Progress<string>(message => Status = message), cts.Token);

            foreach (var finding in report.Findings
                         .OrderBy(f => f.Severity)
                         .ThenBy(f => f.Area, StringComparer.CurrentCultureIgnoreCase)
                         .ThenBy(f => f.Component, StringComparer.CurrentCultureIgnoreCase))
            {
                Findings.Add(finding);
            }

            Report = report;
            ReadSummary = Describe(report, components.Count, clock.Elapsed);
            Status = string.Empty;
        }
        catch (OperationCanceledException)
        {
            _stopped = true;
            Status = "Stopped.";
        }
        catch (Exception ex)
        {
            Status = "The check could not run - " + ex.Message;
            LoadError = ex.Message;
        }
        finally
        {
            if (ReferenceEquals(_cts, cts)) _cts = null;
            cts.Dispose();
            IsRunning = false;
        }
    }

    private void OpenFinding(ReadinessFinding? finding)
    {
        if (finding?.Item is { } item) Source?.OpenDetails(item);
    }

    /// <summary>The findings showing, as a table to paste into a spreadsheet.</summary>
    private void CopyRows() => Status = TableText.Copy(
        ["Severity", "Area", "Component", "Finding"],
        FindingsView.Cast<ReadinessFinding>()
            .Select(f => (IEnumerable<string?>)[f.SeverityLabel, f.Area, f.Component, f.Message])
            .ToList());

    private void Export()
    {
        if (Report is not { } report) return;

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Markdown (*.md)|*.md",
            FileName = $"readiness-{Solution?.UniqueName ?? "solution"}-{Target?.Title ?? "target"}.md".Replace(' ', '-')
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            File.WriteAllText(dialog.FileName, report.ToMarkdown());
            Status = $"Exported to {dialog.FileName}.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Status = "Could not export - " + ex.Message;
        }
    }
}
