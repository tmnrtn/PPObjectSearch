using System.Windows;
using PPObjectSearch.ViewModels;

namespace PPObjectSearch.Views;

/// <summary>Audit a row: a link to it, or its table and id. Stays open, saying what is wrong, until they name a row a tab can read.</summary>
public partial class AuditRowPromptWindow : Window
{
    public AuditRowPromptWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            // Start where something is still needed: the id, when the table is remembered.
            if (DataContext is AuditRowPromptViewModel { UsesLink: false, TableName.Length: > 0, RowId.Length: 0 }) RowIdBox.Focus();
            else LinkBox.Focus();
        };
    }

    private void Show_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is AuditRowPromptViewModel viewModel && viewModel.TryGetReference(out _)) DialogResult = true;
    }

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is AuditRowPromptViewModel viewModel && viewModel.TryConnectInstead(out _)) DialogResult = true;
    }
}
