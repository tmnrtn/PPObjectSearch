using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PPObjectSearch.Services;

namespace PPObjectSearch.Views;

/// <summary>
/// A secondary screen's content - an object's details, Failures, Compare and the like. The same
/// view shows as a tab in the main window or in a <see cref="ScreenWindow"/>, and moves between
/// the two, so what a window used to do as it opened and closed happens here instead: once when
/// the screen is first shown, and once when it closes, from its tab or its window.
/// </summary>
public class ScreenView : UserControl
{
    public static readonly DependencyProperty ScreenTitleProperty = DependencyProperty.Register(
        nameof(ScreenTitle), typeof(string), typeof(ScreenView),
        new PropertyMetadata(string.Empty, (d, e) =>
        {
            if (((ScreenView)d).Screen is { } screen) screen.Title = e.NewValue as string ?? string.Empty;
        }));

    /// <summary>
    /// What F5 runs on this screen - its view model's refresh, bound from the view's root. A screen
    /// that declares none falls back to the Refresh button showing nearest the top.
    /// </summary>
    public static readonly DependencyProperty RefreshCommandProperty = DependencyProperty.Register(
        nameof(RefreshCommand), typeof(ICommand), typeof(ScreenView), new PropertyMetadata(null));

    private bool _shown;

    public ScreenView()
    {
        Loaded += (_, _) =>
        {
            // Moving between a tab and a window loads the view again; its work starts only once.
            if (_shown) return;
            _shown = true;
            OnFirstShown();
        };
    }

    /// <summary>The tab's label and the window's title.</summary>
    public string ScreenTitle
    {
        get => (string)GetValue(ScreenTitleProperty);
        set => SetValue(ScreenTitleProperty, value);
    }

    /// <summary>What F5 runs, ahead of looking for a Refresh button.</summary>
    public ICommand? RefreshCommand
    {
        get => (ICommand?)GetValue(RefreshCommandProperty);
        set => SetValue(RefreshCommandProperty, value);
    }

    /// <summary>The size a window showing this screen opens at.</summary>
    public double WindowWidth { get; set; } = 1180;
    public double WindowHeight { get; set; } = 720;
    public double WindowMinWidth { get; set; }
    public double WindowMinHeight { get; set; }

    /// <summary>The open screen showing this view, once it is opened.</summary>
    public OpenScreen? Screen { get; private set; }

    /// <summary>
    /// F5 on any screen: the refresh it declares, else its Refresh button - the one nearest the top
    /// that is showing, so the header's rather than a section's, and the visible tab's on a screen
    /// with tabs.
    /// </summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.F5 || Keyboard.Modifiers != ModifierKeys.None) return;

        e.Handled = RunRefresh(RefreshCommand, null) ||
                    (FindRefresh(this) is { } button && RunRefresh(button.Command, button.CommandParameter));
    }

    /// <summary>Runs a refresh that can run now; false when there is none, so F5 is left to others.</summary>
    internal static bool RunRefresh(ICommand? command, object? parameter)
    {
        if (command is null || !command.CanExecute(parameter)) return false;

        command.Execute(parameter);
        return true;
    }

    /// <summary>The first Refresh button showing, breadth first - so a header's comes before a section's.</summary>
    internal static Button? FindRefresh(DependencyObject root)
    {
        var queue = new Queue<DependencyObject>();
        queue.Enqueue(root);
        while (queue.Count > 0)
        {
            var node = queue.Dequeue();
            if (node is UIElement { Visibility: not Visibility.Visible }) continue;
            if (node is Button button && IsRefresh(button)) return button;

            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) queue.Enqueue(VisualTreeHelper.GetChild(node, i));
        }

        return null;
    }

    private static bool IsRefresh(Button button) =>
        AutomationProperties.GetName(button) is "Refresh" or "Refresh (F5)" || AutomationProperties.GetAcceleratorKey(button) == "F5";

    /// <summary>The first time the view is on screen, wherever that is.</summary>
    protected virtual void OnFirstShown()
    {
    }

    /// <summary>The screen has closed: stop whatever it still has running.</summary>
    protected virtual void OnScreenClosed()
    {
    }

    /// <summary>Opens this view as a screen: a tab or a window, as the setting says.</summary>
    /// <param name="isDetails">An object's details, which Close all details closes.</param>
    public OpenScreen Open(bool isDetails = false) => Open(ScreenHost.Current, isDetails);

    internal OpenScreen Open(ScreenHost host, bool isDetails)
    {
        Screen = new OpenScreen(this, ScreenTitle, isDetails, OnScreenClosed);

        // A screen of one environment says so on its tab; one across several does not pick one.
        var finder = new ViewModels.AiEnvironmentFinder();
        finder.Add(DataContext);
        if (finder.Found is [var only]) Screen.SetEnvironment(only.Url, only.Title, only.Sku);

        return host.Show(Screen);
    }
}
