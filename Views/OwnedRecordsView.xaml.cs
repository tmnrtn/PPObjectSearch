using System.Windows.Controls;
using System.Windows.Input;
using PPObjectSearch.ViewModels;

namespace PPObjectSearch.Views;

/// <summary>The records one user or team owns, table by table - see the XAML.</summary>
public partial class OwnedRecordsView : ScreenView
{
    public OwnedRecordsView() => InitializeComponent();

    /// <summary>A count still running stops with the window.</summary>
    protected override void OnScreenClosed() => (DataContext as OwnedRecordsViewModel)?.Dispose();

    /// <summary>Enter opens the selected dependent's details, as "Open →" does.</summary>
    private void OnDependentsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None && OpenSelected(sender)) e.Handled = true;
    }

    private void OnDependentsDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.DependencyObject source && ItemsControl.ContainerFromElement((DataGrid)sender, source) is DataGridRow
            && OpenSelected(sender))
        {
            e.Handled = true;
        }
    }

    private bool OpenSelected(object sender)
    {
        if (DataContext is not OwnedRecordsViewModel vm || sender is not DataGrid { SelectedItem: { } item }) return false;
        if (!vm.OpenDependentCommand.CanExecute(item)) return false;

        vm.OpenDependentCommand.Execute(item);
        return true;
    }
}
