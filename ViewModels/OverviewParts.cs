using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using PPObjectSearch.Core;
using PPObjectSearch.Models;
using PPObjectSearch.Services;

namespace PPObjectSearch.ViewModels;

/// <summary>
/// One part of the Overview tab: its heading and count, a note, and its rows in the shape that
/// suits them - a grid, a business rule's outline, a role's privilege pills or a sitemap's tree.
/// </summary>
public abstract class OverviewPart : ObservableObject
{
    public required string Title { get; init; }
    public required int Count { get; init; }
    public string? Note { get; init; }

    /// <summary>"Steps (9)" - the title and count in one, for the grid's accessible name.</summary>
    public string Heading => $"{Title} ({Count:N0})";

    public string CountText => Count.ToString("N0");

    /// <summary>The part as the tab draws it.</summary>
    public static OverviewPart From(OverviewTable table) => table switch
    {
        { Steps: { } steps } => new OverviewStepsPart { Title = table.Title, Count = table.Count, Note = table.Note, Lines = OverviewStepsPart.Outline(steps) },
        { Privileges: { } privileges } => new OverviewPrivilegesPart(privileges) { Title = table.Title, Count = table.Count, Note = table.Note },
        { OtherPrivileges: { } other } => new OverviewOtherPrivilegesPart { Title = table.Title, Count = table.Count, Note = table.Note, Rows = other },
        { Tree: { } tree } => new OverviewTreePart
        {
            Title = table.Title, Count = table.Count, Note = table.Note, AppRoles = table.AppRoles,
            Lines = tree.Select(l => new OverviewTreeRow(l)).ToList()
        },
        { Needed: { } needed } => new OverviewChecksPart
        {
            Title = table.Title, Count = table.Count, Note = table.Note,
            Checks = table.Rows.Select((row, i) => new OverviewCheck(row, i < needed.Count ? needed[i] : [])).ToList()
        },
        _ => new OverviewGridPart { Title = table.Title, Count = table.Count, Note = table.Note, Rows = Grid(table) }
    };

    /// <summary>The columns differ by type, so the grid is handed a DataView.</summary>
    private static System.Data.DataView Grid(OverviewTable table)
    {
        var data = new System.Data.DataTable();
        for (var i = 0; i < table.Columns.Count; i++)
        {
            // Column names must be unique and non-empty; the header is what is shown.
            var name = string.IsNullOrWhiteSpace(table.Columns[i]) ? $"Column {i + 1}" : table.Columns[i];
            data.Columns.Add(UniqueColumnName(data, name), typeof(string));
        }

        foreach (var row in table.Rows)
        {
            data.Rows.Add(row.Take(table.Columns.Count).Select(v => (object?)v ?? DBNull.Value).ToArray());
        }

        return data.DefaultView;
    }

    /// <summary>The name with as few trailing spaces as make it unique; the header still reads the same.</summary>
    private static string UniqueColumnName(System.Data.DataTable data, string name)
    {
        var padding = 0;
        while (data.Columns.Contains(name + new string(' ', padding))) padding++;
        return name + new string(' ', padding);
    }
}

/// <summary>
/// One check on a model-driven app: its severity, what is wrong in a line, where, and - for an
/// issue about missing parts - every component it needs, rather than the first eight.
/// </summary>
public sealed class OverviewCheck(IReadOnlyList<string?> row, IReadOnlyList<string> needed)
{
    public string Severity { get; } = row.ElementAtOrDefault(0) ?? "Warning";
    public bool IsError => Severity == "Error";

    /// <summary>The issue, short when the components it needs are listed below it.</summary>
    public string Issue { get; } = needed.Count > 0
        ? $"Needs {ComponentsText(needed.Count)} the app does not include."
        : row.ElementAtOrDefault(1) ?? string.Empty;

    /// <summary>"a component", "3 components".</summary>
    private static string ComponentsText(int count) => count == 1 ? "a component" : $"{count:N0} components";

    public string Where { get; } = row.ElementAtOrDefault(2) ?? "—";

    public IReadOnlyList<string> Needed { get; } = needed;
    public bool HasNeeded => Needed.Count > 0;
    public string NeededHeading => Needed.Count == 1 ? "1 needed component" : $"{Needed.Count:N0} needed components";

    /// <summary>The needed components, one a line, to paste into a solution's Add existing search.</summary>
    public RelayCommand CopyNeededCommand => _copyNeeded ??= new RelayCommand(_ => CopyText(string.Join(Environment.NewLine, Needed)));
    private RelayCommand? _copyNeeded;

    internal static void CopyText(string text) => ClipboardText.TryCopy(text, out var _);
}

/// <summary>
/// A model-driven app's checks: the app checker's issues and the tab's own, with the count of each
/// severity in the heading and, when there are none, a plain "No problems found".
/// </summary>
public sealed class OverviewChecksPart : OverviewPart
{
    public required IReadOnlyList<OverviewCheck> Checks { get; init; }

    public int ErrorCount => Checks.Count(c => c.IsError);
    public int WarningCount => Checks.Count - ErrorCount;
    public bool HasErrors => ErrorCount > 0;
    public bool HasWarnings => WarningCount > 0;
    public bool IsClean => Checks.Count == 0;

    public string ErrorsText => ErrorCount == 1 ? "1 error" : $"{ErrorCount:N0} errors";
    public string WarningsText => WarningCount == 1 ? "1 warning" : $"{WarningCount:N0} warnings";

    /// <summary>The checks as a table to paste: severity, issue (in full), where.</summary>
    public RelayCommand CopyTableCommand => _copyTable ??= new RelayCommand(_ => OverviewCheck.CopyText(CsvExporter.ToTable(
        Checks.Select(c => CsvExporter.Line(c.Severity, c.HasNeeded ? $"{c.Issue} {string.Join(", ", c.Needed)}" : c.Issue, c.Where))
            .Prepend(CsvExporter.Line("Severity", "Issue", "Where")))));
    private RelayCommand? _copyTable;
}

/// <summary>A part with no shape of its own: a grid of its rows, at full height.</summary>
public sealed class OverviewGridPart : OverviewPart
{
    public required System.Data.DataView Rows { get; init; }
}

/// <summary>
/// One line of a business rule's outline: the keyword (If, Else if, Else, or Then before the first
/// thing a condition does), the rest of the step, and its indent.
/// </summary>
public sealed record OverviewStepLine(string Keyword, string Text, bool IsCondition, Thickness Margin);

/// <summary>A business rule's steps as the designer reads them: conditions, then what each does, indented.</summary>
public sealed class OverviewStepsPart : OverviewPart
{
    public required IReadOnlyList<OverviewStepLine> Lines { get; init; }

    internal static IReadOnlyList<OverviewStepLine> Outline(IReadOnlyList<BusinessRuleStep> steps)
    {
        var lines = new List<OverviewStepLine>(steps.Count);
        BusinessRuleStep? previous = null;

        foreach (var step in steps)
        {
            var condition = step.Kind is BusinessRuleReader.If or BusinessRuleReader.ElseIf or BusinessRuleReader.Else;
            string keyword, text;

            if (condition)
            {
                keyword = step.Kind;
                text = ConditionText(step);
            }
            else
            {
                // "Then" on the first thing a condition does; the rest line up under it.
                keyword = previous is { Kind: BusinessRuleReader.If or BusinessRuleReader.ElseIf or BusinessRuleReader.Else } p && p.Depth < step.Depth
                    ? "Then"
                    : string.Empty;
                text = step.Text;
            }

            lines.Add(new OverviewStepLine(keyword, text, condition, new Thickness(12 + step.Depth * 20, 3, 12, 3)));
            previous = step;
        }

        return lines;
    }

    /// <summary>A condition's text without its leading keyword, which the line shows on its own.</summary>
    private static string ConditionText(BusinessRuleStep step)
    {
        if (step.Text == step.Kind) return string.Empty;
        return step.Text.StartsWith(step.Kind + " ", StringComparison.Ordinal) ? step.Text[(step.Kind.Length + 1)..] : step.Text;
    }
}

/// <summary>
/// One line of a sitemap: an area, a group or an item, what the item opens, notes on why it shows,
/// and - once a user is picked - whether it shows for them.
/// </summary>
public sealed class OverviewTreeRow : ObservableObject
{
    public OverviewTreeRow(OverviewTreeLine line)
    {
        Text = line.Text;
        Opens = line.Opens;
        Depth = line.Depth;
        Notes = line.Notes;
        Needs = line.Needs;
        Margin = new Thickness(12 + line.Depth * 20, 3, 12, 3);
    }

    public string Text { get; }
    public string? Opens { get; }
    public int Depth { get; }
    public Thickness Margin { get; }
    public IReadOnlyList<OverviewNote> Notes { get; }
    public IReadOnlyList<OverviewNeed> Needs { get; }

    public bool IsArea => Depth == 0;
    public bool IsGroup => Depth == 1;
    public bool HasNotes => Notes.Count > 0;

    private bool _isHiddenForUser;
    /// <summary>The picked user would not see it: dimmed.</summary>
    public bool IsHiddenForUser
    {
        get => _isHiddenForUser;
        set => SetProperty(ref _isHiddenForUser, value);
    }

    private string? _userNote;
    /// <summary>Why the picked user would not see the item.</summary>
    public string? UserNote
    {
        get => _userNote;
        set => SetProperty(ref _userNote, value);
    }
}

/// <summary>A sitemap as an indented tree, top to bottom as the app's navigation shows it.</summary>
public sealed class OverviewTreePart : OverviewPart
{
    public required IReadOnlyList<OverviewTreeRow> Lines { get; init; }

    /// <summary>The roles the app is shared with, by name; null when they could not be read.</summary>
    public IReadOnlyList<string>? AppRoles { get; init; }

    private SitemapPreview? _preview;
    /// <summary>Picking a user to see the sitemap as them - set where there is an environment to ask.</summary>
    public SitemapPreview? Preview
    {
        get => _preview;
        set
        {
            if (SetProperty(ref _preview, value)) OnPropertyChanged(nameof(HasPreview));
        }
    }

    public bool HasPreview => Preview is not null;

    /// <summary>
    /// Dims what a user would not see - an item they lack a privilege for, a group or area with
    /// nothing left in it - and says what they see; no user clears it.
    /// </summary>
    public string Apply(string? userName, UserPrivileges? user)
    {
        if (userName is null || user is null)
        {
            foreach (var line in Lines)
            {
                line.IsHiddenForUser = false;
                line.UserNote = null;
            }
            return string.Empty;
        }

        foreach (var line in Lines.Where(l => l.Depth == 2))
        {
            var missing = line.Needs.Where(n => !user.Privileges.Contains(n.PrivilegeName)).Select(n => n.Text).ToList();
            line.IsHiddenForUser = missing.Count > 0;
            line.UserNote = missing.Count > 0 ? $"Hidden for {userName} - no {SitemapReader.JoinAnd(missing)}" : null;
        }

        HideEmptyParents();

        var items = Lines.Where(l => l.Depth == 2).ToList();
        var status = $"{userName} sees {items.Count(l => !l.IsHiddenForUser):N0} of {items.Count:N0} items.";

        if (user.Roles.Contains("System Administrator", StringComparer.OrdinalIgnoreCase))
        {
            status += " As a System Administrator they can open every app.";
        }
        else if (AppRoles is { } appRoles && !user.Roles.Intersect(appRoles, StringComparer.OrdinalIgnoreCase).Any())
        {
            status += " They hold none of the roles the app is shared with, so it is not in their list of apps.";
        }

        return status;
    }

    /// <summary>A group shows only with an item in it, and an area only with a group.</summary>
    private void HideEmptyParents()
    {
        for (var depth = 1; depth >= 0; depth--)
        {
            for (var i = 0; i < Lines.Count; i++)
            {
                if (Lines[i].Depth != depth) continue;
                var children = Lines.Skip(i + 1).TakeWhile(l => l.Depth > depth).Where(l => l.Depth == depth + 1).ToList();
                Lines[i].IsHiddenForUser = children.Count > 0 && children.TrueForAll(c => c.IsHiddenForUser);
            }
        }
    }
}

/// <summary>Picks a user and shows the sitemap as they would see it, from every role they hold.</summary>
public sealed class SitemapPreview : ObservableObject
{
    private readonly OverviewTreePart _part;
    private readonly Func<CancellationToken, Task<IReadOnlyList<UserInfo>>> _readUsers;
    private readonly Func<Guid, CancellationToken, Task<UserPrivileges>> _readPrivileges;
    private bool _usersRead;

    public SitemapPreview(
        OverviewTreePart part,
        Func<CancellationToken, Task<IReadOnlyList<UserInfo>>> readUsers,
        Func<Guid, CancellationToken, Task<UserPrivileges>> readPrivileges)
    {
        _part = part;
        _readUsers = readUsers;
        _readPrivileges = readPrivileges;
        StartCommand = new AsyncRelayCommand(_ => StartAsync());
        ShowCommand = new AsyncRelayCommand(_ => ShowAsync(), _ => SelectedUser is not null);
        ClearCommand = new RelayCommand(_ => Clear());
    }

    public ObservableCollection<UserInfo> Users { get; } = new();

    private UserInfo? _selectedUser;
    public UserInfo? SelectedUser
    {
        get => _selectedUser;
        set
        {
            if (SetProperty(ref _selectedUser, value)) ShowCommand.RaiseCanExecuteChanged();
        }
    }

    private bool _isOpen;
    /// <summary>The user picker is showing.</summary>
    public bool IsOpen
    {
        get => _isOpen;
        private set => SetProperty(ref _isOpen, value);
    }

    private string _status = string.Empty;
    public string Status
    {
        get => _status;
        private set => SetProperty(ref _status, value);
    }

    public AsyncRelayCommand StartCommand { get; }
    public AsyncRelayCommand ShowCommand { get; }
    public RelayCommand ClearCommand { get; }

    /// <summary>Opens the picker, reading the enabled users the first time.</summary>
    internal async Task StartAsync()
    {
        IsOpen = true;
        if (_usersRead) return;

        Status = "Reading users…";
        try
        {
            foreach (var user in (await _readUsers(CancellationToken.None)).Where(u => !u.IsDisabled)) Users.Add(user);
            _usersRead = true;
            Status = string.Empty;
        }
        catch (Exception ex)
        {
            Status = "Could not read the users - " + ex.Message;
        }
    }

    internal async Task ShowAsync()
    {
        if (SelectedUser is not { } user) return;

        Status = $"Reading {user.FullName}'s roles…";
        try
        {
            var privileges = await _readPrivileges(user.SystemUserId, CancellationToken.None);
            Status = _part.Apply(user.FullName, privileges);
        }
        catch (Exception ex)
        {
            _part.Apply(null, null);
            Status = $"Could not read {user.FullName}'s roles - " + ex.Message;
        }
    }

    private void Clear()
    {
        _part.Apply(null, null);
        SelectedUser = null;
        IsOpen = false;
        Status = string.Empty;
    }
}

/// <summary>A role's other privileges - Export to Excel, Bulk delete - with each one's reach as a pill.</summary>
public sealed class OverviewOtherPrivilegesPart : OverviewPart
{
    public required IReadOnlyList<MiscPrivilege> Rows { get; init; }
}

/// <summary>
/// A role's table privileges as depth pills, the same as Environment admin: filtered by table, and
/// the first <see cref="FirstRows"/> shown until the rest are asked for.
/// </summary>
public sealed class OverviewPrivilegesPart : OverviewPart
{
    /// <summary>Enough to see what the role is about without a page of pills.</summary>
    public const int FirstRows = 25;

    private readonly IReadOnlyList<PrivilegeMatrixRow> _all;
    private readonly HashSet<object> _first;

    public OverviewPrivilegesPart(IReadOnlyList<PrivilegeMatrixRow> rows)
    {
        _all = rows;
        _first = rows.Take(FirstRows).ToHashSet<object>(ReferenceEqualityComparer.Instance);
        RowsView = new ListCollectionView(rows.ToList()) { Filter = Matches };
        ShowAllCommand = new RelayCommand(_ => ShowingAll = true, _ => !ShowingAll);
    }

    public ICollectionView RowsView { get; }

    private string _filter = string.Empty;
    public string Filter
    {
        get => _filter;
        set
        {
            if (!SetProperty(ref _filter, value ?? string.Empty)) return;
            Refresh();
        }
    }

    private bool _showingAll;
    public bool ShowingAll
    {
        get => _showingAll;
        private set
        {
            if (!SetProperty(ref _showingAll, value)) return;
            ShowAllCommand.RaiseCanExecuteChanged();
            Refresh();
        }
    }

    public RelayCommand ShowAllCommand { get; }

    /// <summary>Rows held back: none while filtering, or once all are shown.</summary>
    public bool HasMore => !ShowingAll && Filter.Length == 0 && _all.Count > FirstRows;

    public string ShowAllLabel => $"Show all {_all.Count:N0} tables";

    /// <summary>Said where the grid would be when the filter matches nothing.</summary>
    public bool NothingMatches => Filter.Length > 0 && RowsView.IsEmpty;

    private bool Matches(object row)
    {
        if (row is not PrivilegeMatrixRow privilege) return false;
        if (Filter.Length > 0) return privilege.Table.Contains(Filter.Trim(), StringComparison.OrdinalIgnoreCase);

        return ShowingAll || _first.Contains(privilege);
    }

    private void Refresh()
    {
        RowsView.Refresh();
        OnPropertyChanged(nameof(HasMore));
        OnPropertyChanged(nameof(NothingMatches));
    }
}
