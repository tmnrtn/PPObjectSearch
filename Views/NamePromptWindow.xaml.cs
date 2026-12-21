using System.Windows;
using System.Windows.Controls;

namespace PPObjectSearch.Views;

/// <summary>Asks for one name - saving a new configuration, or renaming one.</summary>
public partial class NamePromptWindow : Window
{
    private Func<string, string?>? _validate;

    public NamePromptWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    /// <summary>
    /// The trimmed name, or null if the dialog was cancelled. <paramref name="confirm"/> is the
    /// button's verb - "Save search", "Rename" - never "OK"; it stays unavailable while the name is
    /// blank. <paramref name="validate"/> says why a name cannot be used, or null when it can: the
    /// reason is shown under the box and the dialog stays open for another name.
    /// </summary>
    public static string? Ask(Window? owner, string title, string prompt, string initial, string confirm,
        Func<string, string?>? validate = null)
    {
        var window = new NamePromptWindow { Title = title, Owner = owner, _validate = validate };
        window.Prompt.Text = prompt;
        window.NameBox.Text = initial;
        window.ConfirmButton.Content = confirm;
        window.UpdateConfirm();

        if (window.ShowDialog() != true) return null;

        var name = window.NameBox.Text.Trim();
        return name.Length == 0 ? null : name;
    }

    private void UpdateConfirm()
    {
        if (ConfirmButton is null) return;
        ConfirmButton.IsEnabled = NameBox.Text.Trim().Length > 0;
    }

    /// <summary>A new name clears the last one's problem, and a blank one cannot be confirmed.</summary>
    private void NameBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (Problem is not null) Problem.Visibility = Visibility.Collapsed;
        UpdateConfirm();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0) return;

        if (_validate?.Invoke(name) is { } problem)
        {
            Problem.Text = problem;
            Problem.Visibility = Visibility.Visible;
            NameBox.Focus();
            NameBox.SelectAll();
            return;
        }

        DialogResult = true;
    }
}
