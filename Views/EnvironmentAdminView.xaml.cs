using System.Windows;
using System.Windows.Input;
using PPObjectSearch.ViewModels;

namespace PPObjectSearch.Views;

/// <summary>Users, teams, security roles, mailboxes, queues and plug-ins in one environment - see the XAML.</summary>
public partial class EnvironmentAdminView : ScreenView
{
    public EnvironmentAdminView()
    {
        InitializeComponent();
    }

    private EnvironmentAdminViewModel? ViewModel => DataContext as EnvironmentAdminViewModel;

    protected override void OnScreenClosed() => ViewModel?.Dispose();

    /// <summary>A plug-in node selected from code - a link, Back, a search - scrolls into view.</summary>
    private void OnPluginNodeSelected(object sender, RoutedEventArgs e)
    {
        if (e.OriginalSource is System.Windows.Controls.TreeViewItem item) item.BringIntoView();
    }

    /// <summary>Enter opens the selected registration's details, as on every other list.</summary>
    private void OnPluginTreeKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || ViewModel?.Plugins is not { } plugins) return;
        if (!plugins.OpenDetailsCommand.CanExecute(null)) return;

        plugins.OpenDetailsCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>
    /// A double-click on a step, an image or another row with nothing under it opens its details;
    /// on a row with children it still expands it.
    /// </summary>
    private void OnPluginTreeDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ViewModel?.Plugins is not { SelectedNode: { Children.Count: 0 } } plugins) return;
        if (e.OriginalSource is not DependencyObject source || ItemUnder(source) is not { IsSelected: true }) return;
        if (!plugins.OpenDetailsCommand.CanExecute(null)) return;

        plugins.OpenDetailsCommand.Execute(null);
        e.Handled = true;
    }

    private static System.Windows.Controls.TreeViewItem? ItemUnder(DependencyObject source)
    {
        for (var node = source; node is not null; node = System.Windows.Media.VisualTreeHelper.GetParent(node))
        {
            if (node is System.Windows.Controls.TreeViewItem item) return item;
            if (node is not System.Windows.Media.Visual) return null;
        }

        return null;
    }

    /// <summary>Alt+Left and Alt+Right, as in a browser. Alt makes the key arrive as a system key.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled || Keyboard.Modifiers != ModifierKeys.Alt || ViewModel is not { } vm) return;

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Left && vm.BackCommand.CanExecute(null)) { vm.BackCommand.Execute(null); e.Handled = true; }
        else if (key == Key.Right && vm.ForwardCommand.CanExecute(null)) { vm.ForwardCommand.Execute(null); e.Handled = true; }
    }

    /// <summary>The mouse's back and forward buttons.</summary>
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseDown(e);
        if (ViewModel is not { } vm) return;

        if (e.ChangedButton == MouseButton.XButton1 && vm.BackCommand.CanExecute(null)) { vm.BackCommand.Execute(null); e.Handled = true; }
        else if (e.ChangedButton == MouseButton.XButton2 && vm.ForwardCommand.CanExecute(null)) { vm.ForwardCommand.Execute(null); e.Handled = true; }
    }
}
