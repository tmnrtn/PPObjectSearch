using System.Collections.ObjectModel;
using System.Windows;
using PPObjectSearch.Ai;
using PPObjectSearch.Auth;
using PPObjectSearch.Core;
using PPObjectSearch.Services;

namespace PPObjectSearch.ViewModels;

/// <summary>
/// Owns the environment tabs. Tabs are independent connections - they may target different
/// environments in different tenants, signed in as different accounts - but they share one
/// MSAL token cache so an account already used elsewhere is reused without another prompt.
/// </summary>
public sealed class ShellViewModel : ObservableObject
{
    private readonly AppSettings _settings;
    private readonly string _settingsPath;
    private readonly System.Net.Http.HttpMessageHandler _updateHandler;
    private readonly AuthenticationService _auth;

    public ShellViewModel() : this(AppSettings.FilePath, Core.RetryHandler.Shared)
    {
    }

    /// <summary>
    /// Settings read from and saved to the given file, the update check sent through the given
    /// handler, and screens opened through the given host - the app's own unless one is given.
    /// </summary>
    internal ShellViewModel(string settingsPath, System.Net.Http.HttpMessageHandler updateHandler, ScreenHost? screens = null)
    {
        _settingsPath = settingsPath;
        _updateHandler = updateHandler;
        _settings = AppSettings.Load(settingsPath);
        _auth = new AuthenticationService(_settings.ClientId);
        Screens = screens ?? ScreenHost.Current;
        Screens.Placement = _settings.OpenScreensIn;

        AddTabCommand = new RelayCommand(_ => AddTab());
        GlobalSearchCommand = new RelayCommand(_ => OpenGlobalSearch());
        CompareCommand = new RelayCommand(_ => OpenCompare());
        CompareDataCommand = new RelayCommand(_ => OpenDataCompare());
        ReadinessCommand = new RelayCommand(p => OpenReadiness(p as EnvironmentSessionViewModel));
        TableSettingsCommand = new RelayCommand(_ => OpenTableSettings());
        CommandPaletteCommand = new RelayCommand(_ => OpenCommandPalette());
        CloseTabCommand = new RelayCommand(CloseTab, p => Sessions.Count > 1 || p is not null);
        CloseCurrentCommand = new RelayCommand(_ => CloseCurrent());
        MoveTabLeftCommand = new RelayCommand(_ => MoveSelectedTab(-1));
        MoveTabRightCommand = new RelayCommand(_ => MoveSelectedTab(+1));
        SignOutAllCommand = new AsyncRelayCommand(_ => SignOutAllAsync());
        CloseAllDetailsCommand = new RelayCommand(_ => DetailsWindows.CloseAll(), _ => OpenDetailsCount > 0);
        DetailsWindows.Changed += (_, _) =>
        {
            OnPropertyChanged(nameof(OpenDetailsCount));
            OnPropertyChanged(nameof(HasOpenDetails));
            OnPropertyChanged(nameof(CloseAllDetailsLabel));
            CloseAllDetailsCommand.RaiseCanExecuteChanged();
        };
        OpenLogFolderCommand = new RelayCommand(_ => OpenLogFolder());
        SetThemeCommand = new RelayCommand(p =>
        {
            if (Enum.TryParse<AppTheme>(p as string, out var theme)) Theme = theme;
        });
        SetScreenPlacementCommand = new RelayCommand(p =>
        {
            if (Enum.TryParse<ScreenPlacement>(p as string, out var placement)) OpenScreensIn = placement;
        });

        ShowAiSettings = OpenAiSettings;
        Ai = new AiService(_settings.Ai ??= new AiSettings(), () => _settings.Save(_settingsPath), new AiKeyStore());
        AiService.Current = Ai;
        AiWorkspace = new AiWorkspace(Sessions, Screens, () => SelectedSession, Ai.Settings);
        Ai.Workspace = AiWorkspace;
        Ai.Changed += (_, _) =>
        {
            foreach (var session in Sessions) session.RaiseAiAllowed();
        };
        ToggleAiPanelCommand = new RelayCommand(_ => IsAiPanelOpen = !IsAiPanelOpen);
        ToggleSidebarCommand = new RelayCommand(_ => IsSidebarCollapsed = !IsSidebarCollapsed);
        OpenAiSettingsCommand = new RelayCommand(_ => ShowAiSettings(null));
        AiAssistantViewModel.OpenSettings = kind => ShowAiSettings(kind);
        Screens.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ScreenHost.SelectedTab)) OnPropertyChanged(nameof(CurrentAssistant));
        };
        Screens.Changed += (_, _) => MarkOtherEnvironments();
        NextScreenCommand = new RelayCommand(_ => Screens.Step(+1));
        PreviousScreenCommand = new RelayCommand(_ => Screens.Step(-1));

        RestoreTabs();
        _ = CheckForUpdateAsync();
    }

    /// <summary>Ctrl+Tab and Ctrl+Shift+Tab: along the tab strip.</summary>
    public RelayCommand NextScreenCommand { get; }
    public RelayCommand PreviousScreenCommand { get; }

    /// <summary>Screens of another environment than the one selected read quieter in the strip.</summary>
    private void MarkOtherEnvironments()
    {
        var selected = SelectedSession?.EnvironmentUrl;
        foreach (var screen in Screens.Open)
        {
            screen.IsOtherEnvironment = screen.EnvironmentUrl is { } url &&
                                        !string.Equals(url, selected, StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>The AI assistant: its provider, settings and keys.</summary>
    public AiService Ai { get; }

    /// <summary>The app as the assistant's tools see it.</summary>
    public AiWorkspace AiWorkspace { get; }

    /// <summary>Ctrl+Shift+I: shows or hides the assistant beside the screen showing.</summary>
    public RelayCommand ToggleAiPanelCommand { get; }

    public RelayCommand OpenAiSettingsCommand { get; }

    /// <summary>Opens Ask AI settings, with a provider chosen when one is given; replaced in tests.</summary>
    internal Action<AiProviderKind?> ShowAiSettings { get; set; }

    private void OpenAiSettings(AiProviderKind? provider)
    {
        var environments = Sessions
            .Where(s => !string.IsNullOrWhiteSpace(s.EnvironmentUrl))
            .Select(s => new AiEnvironment(s.Title, s.EnvironmentUrl, s.EnvironmentSku))
            .ToList();

        var vm = new AiSettingsViewModel(Ai, environments);
        if (provider is { } kind)
        {
            // Chosen from the panel's cards: that provider, and Ask AI on.
            vm.Provider = kind;
            vm.IsEnabled = true;
        }
        new Views.AiSettingsWindow { DataContext = vm, Owner = Application.Current.MainWindow }.ShowDialog();
    }

    /// <summary>Whether the assistant panel shows beside the main window's screen. Remembered in settings.</summary>
    public bool IsAiPanelOpen
    {
        get => Ai.Settings.IsPanelOpen;
        set
        {
            if (Ai.Settings.IsPanelOpen == value) return;
            Ai.Settings.IsPanelOpen = value;
            _settings.Save(_settingsPath);
            OnPropertyChanged();
        }
    }

    /// <summary>Folds the sidebar to a rail of icons, or opens it again (Ctrl+B).</summary>
    public RelayCommand ToggleSidebarCommand { get; }

    /// <summary>
    /// Whether the sidebar is a 48px rail of icons rather than the full list, giving the screen its
    /// width back. Remembered in settings.
    /// </summary>
    public bool IsSidebarCollapsed
    {
        get => _settings.IsSidebarCollapsed;
        set
        {
            if (_settings.IsSidebarCollapsed == value) return;
            _settings.IsSidebarCollapsed = value;
            _settings.Save(_settingsPath);
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// The conversation for what the main window shows: the screen tab in front, or else the
    /// selected environment. Each keeps its own.
    /// </summary>
    public AiAssistantViewModel? CurrentAssistant
    {
        get
        {
            if (Screens.SelectedTab is { } screen)
                return AiAssistantViewModel.For(screen, () => AiWorkspace.ReadView(screen, screen.Title), () => AiWorkspace.Describe(screen));

            if (SelectedSession is { } session)
                return AiAssistantViewModel.For(session, () => AiWorkspace.ReadView(session, session.Title) ?? AiWorkspace.Summary(session),
                    () => AiWorkspace.Describe(session));

            return null;
        }
    }

    private Services.AvailableUpdate? _update;
    /// <summary>A newer release, when the daily check found one.</summary>
    public Services.AvailableUpdate? Update
    {
        get => _update;
        private set
        {
            if (!SetProperty(ref _update, value)) return;
            OnPropertyChanged(nameof(HasUpdate));
            OnPropertyChanged(nameof(UpdateLabel));
        }
    }

    public bool HasUpdate => Update is not null;
    public string UpdateLabel => Update is null ? string.Empty : $"Version {Update.Version} is available";

    public RelayCommand OpenUpdateCommand => _openUpdateCommand ??= new RelayCommand(_ =>
    {
        if (Update is { } update) LinkLauncher.Open(update.Url, null);
    });
    private RelayCommand? _openUpdateCommand;

    /// <summary>
    /// Once a day at most, in the background: is there a newer release? Off with CheckForUpdates
    /// set to false in settings.json, for machines that should not reach out to GitHub.
    /// </summary>
    private async Task CheckForUpdateAsync()
    {
        if (!_settings.CheckForUpdates) return;
        if (_settings.LastUpdateCheck is { } last && DateTimeOffset.Now - last < UpdateCheck.Interval) return;

        using var http = new System.Net.Http.HttpClient(_updateHandler, disposeHandler: false)
        {
            Timeout = TimeSpan.FromSeconds(20)
        };

        Update = await UpdateCheck.CheckAsync(Core.AppVersion.Version, http);

        _settings.LastUpdateCheck = DateTimeOffset.Now;
        _settings.Save(_settingsPath);
    }

    public ObservableCollection<EnvironmentSessionViewModel> Sessions { get; } = new();

    /// <summary>Why settings.json could not be read at startup, if it could not.</summary>
    public string? SettingsProblem => _settings.LoadProblem;

    public RelayCommand AddTabCommand { get; }
    public RelayCommand CloseTabCommand { get; }

    /// <summary>Ctrl+W: the screen tab showing, or - when the environment shows - its tab.</summary>
    public RelayCommand CloseCurrentCommand { get; }
    public RelayCommand MoveTabLeftCommand { get; }
    public RelayCommand MoveTabRightCommand { get; }
    public AsyncRelayCommand SignOutAllCommand { get; }
    public RelayCommand CloseAllDetailsCommand { get; }

    /// <summary>Object details windows open across every tab.</summary>
    public static int OpenDetailsCount => DetailsWindows.Count;
    public static bool HasOpenDetails => OpenDetailsCount > 0;
    public static string CloseAllDetailsLabel => $"Close all details ({OpenDetailsCount})";
    public RelayCommand GlobalSearchCommand { get; }
    public RelayCommand CompareCommand { get; }
    public RelayCommand CompareDataCommand { get; }
    public RelayCommand ReadinessCommand { get; }

    /// <summary>Ctrl+Shift+A: audit, change tracking, Synapse Link and search, across environments.</summary>
    public RelayCommand TableSettingsCommand { get; }

    /// <summary>Ctrl+K: every command, environment and object, by typing.</summary>
    public RelayCommand CommandPaletteCommand { get; }

    private void OpenCommandPalette()
    {
        var palette = new Views.CommandPaletteWindow { DataContext = new CommandPaletteViewModel(this) };
        palette.PlaceOver(Application.Current.MainWindow);
        palette.Show();
        palette.Activate();
    }
    public RelayCommand SetThemeCommand { get; }
    public RelayCommand OpenLogFolderCommand { get; }

    private static void OpenLogFolder()
    {
        try
        {
            System.IO.Directory.CreateDirectory(Log.Folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = Log.Folder,
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            MessageBox.Show($"The log folder could not be opened: {ex.Message}\n\n{Log.Folder}",
                "PPObjectSearch", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Light, Dark or System; applied at once and remembered in settings.</summary>
    public AppTheme Theme
    {
        get => _settings.Theme;
        set
        {
            if (_settings.Theme == value) return;

            _settings.Theme = value;
            _settings.Save(_settingsPath);
            ApplyTheme(value);

            OnPropertyChanged();
            OnPropertyChanged(nameof(IsSystemTheme));
            OnPropertyChanged(nameof(IsLightTheme));
            OnPropertyChanged(nameof(IsDarkTheme));
        }
    }

    /// <summary>Puts a theme on screen; replaced in tests, which have no application to theme.</summary>
    internal Action<AppTheme> ApplyTheme { get; set; } = ThemeManager.Apply;

    /// <summary>Shows a message and returns the button pressed; replaced in tests.</summary>
    /// <summary>Asks a question in the app's own dialog; replaced in tests.</summary>
    internal Func<AskRequest, bool> Ask { get; set; } = Asking.Show;

    internal Func<string, MessageBoxButton, MessageBoxImage, MessageBoxResult> ShowMessage { get; set; } =
        (message, buttons, image) => MessageBox.Show(message, "PPObjectSearch", buttons, image);

    public bool IsSystemTheme => Theme == AppTheme.System;
    public bool IsLightTheme => Theme == AppTheme.Light;
    public bool IsDarkTheme => Theme == AppTheme.Dark;

    /// <summary>Secondary screens - details, Failures, Compare and the rest - in tabs and windows.</summary>
    public ScreenHost Screens { get; }

    public RelayCommand SetScreenPlacementCommand { get; }

    /// <summary>Where new screens open: tabs in the main window, or windows of their own. Remembered in settings.</summary>
    public ScreenPlacement OpenScreensIn
    {
        get => _settings.OpenScreensIn;
        set
        {
            if (_settings.OpenScreensIn == value) return;

            _settings.OpenScreensIn = value;
            _settings.Save(_settingsPath);
            Screens.Placement = value;

            OnPropertyChanged();
            OnPropertyChanged(nameof(OpensScreensInTabs));
            OnPropertyChanged(nameof(OpensScreensInWindows));
        }
    }

    public bool OpensScreensInTabs => OpenScreensIn == ScreenPlacement.Tab;
    public bool OpensScreensInWindows => OpenScreensIn == ScreenPlacement.Window;

    private void OpenGlobalSearch()
    {
        if (!RequireConnectedTabs(1, "Connect at least one environment first.")) return;

        new Views.GlobalSearchView { DataContext = new GlobalSearchViewModel(Sessions) }.Open();
    }

    private void OpenCompare()
    {
        if (!RequireConnectedTabs(2, "Connect at least two environments to compare them.")) return;

        new Views.CompareView { DataContext = new CompareViewModel(Sessions) }.Open();
    }

    /// <summary>
    /// Reference data is rows rather than components, so it has its own window: nothing it needs
    /// is in memory already, and which tables to read is a saved configuration rather than a
    /// property of the tabs.
    /// </summary>
    /// <param name="source">The tab whose solution to check, when opened from its Solution tools.</param>
    private void OpenReadiness(EnvironmentSessionViewModel? source)
    {
        if (!RequireConnectedTabs(2, "Connect the environment the solution comes from and the one it is going to.")) return;

        new Views.ReadinessView { DataContext = new ReadinessViewModel(Sessions, source) }.Open();
    }

    /// <summary>
    /// One environment is enough - its audit gaps, link state and search index are worth seeing on
    /// their own - though the point is usually to compare several.
    /// </summary>
    private void OpenTableSettings()
    {
        if (!RequireConnectedTabs(1, "Connect at least one environment first.")) return;

        new Views.TableSettingsView { DataContext = new TableSettingsViewModel(Sessions, _settings, SelectedSession, s => s.Save(_settingsPath)) }.Open();
    }

    private void OpenDataCompare()
    {
        if (!RequireConnectedTabs(2, "Connect at least two environments to compare their data.")) return;

        new Views.ReferenceDataCompareView { DataContext = new ReferenceDataCompareViewModel(Sessions, _settings) }.Open();
    }

    private bool RequireConnectedTabs(int minimum, string message)
    {
        if (Sessions.Count(s => s.IsConnected) >= minimum) return true;

        ShowMessage(message, MessageBoxButton.OK, MessageBoxImage.Information);
        return false;
    }

    private EnvironmentSessionViewModel? _selectedSession;
    public EnvironmentSessionViewModel? SelectedSession
    {
        get => _selectedSession;
        set
        {
            // Choosing an environment shows it, rather than whichever screen tab was in front.
            if (!SetProperty(ref _selectedSession, value)) return;
            Screens.ShowHome();
            MarkOtherEnvironments();
            OnPropertyChanged(nameof(CurrentAssistant));
        }
    }

    private void RestoreTabs()
    {
        var tabs = _settings.Tabs?.Where(t => !string.IsNullOrWhiteSpace(t.EnvironmentUrl)).ToList();

        if (tabs is { Count: > 0 })
        {
            foreach (var tab in tabs) Sessions.Add(CreateSession(tab));
        }
        else
        {
            Sessions.Add(CreateSession(null));
        }

        SelectedSession = Sessions[0];
    }

    private EnvironmentSessionViewModel CreateSession(TabState? state)
    {
        var session = new EnvironmentSessionViewModel(_auth, _settings, state);
        session.StateChanged += (_, _) => SaveTabs();

        // Tabs share one settings object, so another tab on the same environment is already
        // allowed or blocked - it only needs telling to show it.
        session.WriteAllowlistChanged += (_, _) =>
        {
            foreach (var other in Sessions) other.RaiseWriteAllowlist();
        };
        return session;
    }

    private void AddTab()
    {
        var session = CreateSession(null);
        Sessions.Add(session);
        SelectedSession = session;
        SaveTabs();
    }

    /// <summary>A new tab on an environment, selected and connected - for a link to one no tab is connected to.</summary>
    public async Task<EnvironmentSessionViewModel> ConnectNewTabAsync(string host)
    {
        var session = CreateSession(null);
        session.EnvironmentUrl = "https://" + host;
        Sessions.Add(session);
        SelectedSession = session;
        SaveTabs();
        await session.ConnectAsync();
        return session;
    }

    private void CloseTab(object? parameter)
    {
        if (parameter is not EnvironmentSessionViewModel session) return;

        var index = Sessions.IndexOf(session);
        if (index < 0) return;

        Sessions.Remove(session);
        session.Dispose();

        // Never leave the window empty - a closed last tab becomes a fresh one.
        if (Sessions.Count == 0) Sessions.Add(CreateSession(null));

        SelectedSession = Sessions[Math.Clamp(index, 0, Sessions.Count - 1)];
        SaveTabs();
        CloseTabCommand.RaiseCanExecuteChanged();
    }

    private void CloseCurrent()
    {
        if (Screens.SelectedTab is { } screen) Screens.Close(screen);
        else if (CloseTabCommand.CanExecute(SelectedSession)) CloseTab(SelectedSession);
    }

    private void MoveSelectedTab(int offset)
    {
        if (SelectedSession is null) return;
        MoveTab(SelectedSession, Sessions.IndexOf(SelectedSession) + offset);
    }

    /// <summary>
    /// Tab order is the order saved to settings, so a moved tab stays where it was put.
    /// </summary>
    public void MoveTab(EnvironmentSessionViewModel session, int newIndex)
    {
        var oldIndex = Sessions.IndexOf(session);
        if (oldIndex < 0) return;

        newIndex = Math.Clamp(newIndex, 0, Sessions.Count - 1);
        if (newIndex == oldIndex) return;

        var selected = SelectedSession;
        Sessions.Move(oldIndex, newIndex);

        // The TabControl can drop its selection while the item moves - put it back.
        SelectedSession = selected;
        OnPropertyChanged(nameof(SelectedSession));

        SaveTabs();
    }

    private async Task SignOutAllAsync()
    {
        if (!Ask(new AskRequest("Sign out of every account?",
                "Every tab's data is cleared, with the cached component lists. The tabs stay, ready to sign in again.")
            {
                Confirm = "Sign out of all"
            }))
        {
            return;
        }

        await _auth.SignOutAllAsync();

        // Cached component lists are environment data - they go with the accounts.
        ComponentCache.Clear();

        foreach (var session in Sessions) session.Reset("Signed out.");
        SaveTabs();
    }

    public void SaveTabs()
    {
        _settings.Tabs = Sessions
            .Select(s => s.ToState())
            .Where(s => !string.IsNullOrWhiteSpace(s.EnvironmentUrl))
            .ToList();

        _settings.Save(_settingsPath);
    }

    public void Shutdown()
    {
        SaveTabs();

        // Screen windows are not owned by the main window, so they are closed with it here.
        Screens.CloseAll();
        foreach (var session in Sessions) session.Dispose();
    }
}
