using System.Windows;
using System.Windows.Input;
using PPObjectSearch.ViewModels;

namespace PPObjectSearch.Views;

public partial class ReferenceEntitySettingsWindow : Window
{
    public ReferenceEntitySettingsWindow() => InitializeComponent();

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is not ReferenceEntitySettingsViewModel viewModel) return;

        // Closing on an unusable key would save a configuration that cannot run, so the dialog
        // stays open and says what is missing, under the key choice.
        if (!viewModel.Apply(out _)) return;

        DialogResult = true;
    }

    /// <summary>
    /// The grid is read-only and its ticks take no focus, so the keyboard reaches Compare through
    /// the row: Space ticks or unticks it on the row, or rows, selected.
    /// </summary>
    private void Columns_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || Keyboard.Modifiers != ModifierKeys.None) return;
        if (DataContext is not ReferenceEntitySettingsViewModel) return;

        var rows = ColumnsGrid.SelectedItems.OfType<ColumnChoice>().ToList();
        if (rows.Count == 0 && ColumnsGrid.CurrentItem is ColumnChoice current) rows.Add(current);
        if (rows.Count == 0) return;

        ReferenceEntitySettingsViewModel.ToggleCompared(rows);
        e.Handled = true;
    }
}
