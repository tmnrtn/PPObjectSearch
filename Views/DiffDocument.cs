using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using PPObjectSearch.Core;

namespace PPObjectSearch.Views;

public enum DiffSide
{
    Left,
    Right
}

/// <summary>
/// Renders <see cref="DiffRow"/>s into a RichTextBox, which keeps the text selectable and
/// copyable while still allowing per-line and per-word highlighting - neither a DataGrid cell
/// nor a plain TextBox can do both.
///
/// Colours are resource references rather than brushes, so a theme change repaints an open diff.
/// </summary>
public static class DiffDocument
{
    private const double LineHeight = 19;
    private const double NumberWidth = 36;
    private const double MarkerWidth = 14;
    private const double GutterWidth = NumberWidth + MarkerWidth;

    /// <summary>Roughly one monospace character at the document's font size.</summary>
    private const double CharWidth = 7.5;

    /// <summary>The theme brush for line numbers and notes.</summary>
    private const string MutedBrush = "Muted";

    /// <summary>
    /// Each line is a paragraph with its own elements, and a FlowDocument does not virtualise, so
    /// a diff is drawn up to this many rows and says how many more there are - a definition of tens
    /// of thousands of lines would otherwise hang the window while it is built.
    /// </summary>
    private const int MaxRenderedRows = 20000;

    public static readonly DependencyProperty RowsProperty = DependencyProperty.RegisterAttached(
        "Rows",
        typeof(IEnumerable),
        typeof(DiffDocument),
        new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty SideProperty = DependencyProperty.RegisterAttached(
        "Side",
        typeof(DiffSide),
        typeof(DiffDocument),
        new PropertyMetadata(DiffSide.Left, OnChanged));

    public static void SetRows(DependencyObject element, IEnumerable? value) => element.SetValue(RowsProperty, value);

    public static IEnumerable? GetRows(DependencyObject element) => (IEnumerable?)element.GetValue(RowsProperty);

    public static void SetSide(DependencyObject element, DiffSide value) => element.SetValue(SideProperty, value);

    public static DiffSide GetSide(DependencyObject element) => (DiffSide)element.GetValue(SideProperty);

    private static void OnChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not RichTextBox box) return;

        var side = GetSide(box);
        var document = new FlowDocument
        {
            FontSize = 12,
            PagePadding = new Thickness(0, 4, 8, 4),
            LineHeight = LineHeight,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,

            // Wrapping would let the two panes drift out of step, so lines are kept whole and
            // the panes scroll sideways together instead - wide enough for the longest line.
            PageWidth = 4000
        };
        document.SetResourceReference(TextElement.FontFamilyProperty, "MonoFont");
        document.SetResourceReference(TextElement.ForegroundProperty, "Text");

        var rows = (GetRows(box) ?? Array.Empty<object>()).OfType<DiffRow>().ToList();

        var longest = rows.Count == 0 ? 0 : rows.Max(r => Math.Max(Length(r.Left), Length(r.Right)));
        document.PageWidth = Math.Max(4000, GutterWidth + 16 + longest * CharWidth);

        var number = 0;
        foreach (var row in rows.Take(MaxRenderedRows))
        {
            var present = (side == DiffSide.Left ? row.Left : row.Right) is not null;
            if (present) number++;

            document.Blocks.Add(BuildLine(row, side, present ? number : null));
        }

        if (rows.Count > MaxRenderedRows)
        {
            var more = new Paragraph(new Run(
                $"… {rows.Count - MaxRenderedRows:N0} more line(s) not shown. Copy the value to see it whole."))
            {
                Margin = new Thickness(GutterWidth, 4, 0, 0),
                FontStyle = FontStyles.Italic
            };
            more.SetResourceReference(TextElement.ForegroundProperty, MutedBrush);
            document.Blocks.Add(more);
        }

        if (document.Blocks.Count == 0)
        {
            var empty = new Paragraph(new Run("(no value)")) { Margin = new Thickness(GutterWidth, 0, 0, 0), FontStyle = FontStyles.Italic };
            empty.SetResourceReference(TextElement.ForegroundProperty, MutedBrush);
            document.Blocks.Add(empty);
        }

        box.Document = document;
    }

    private static int Length(IReadOnlyList<DiffRun>? runs) => runs?.Sum(r => r.Text.Length) ?? 0;

    private static Paragraph BuildLine(DiffRow row, DiffSide side, int? lineNumber)
    {
        var runs = side == DiffSide.Left ? row.Left : row.Right;
        var paragraph = new Paragraph { Margin = default };

        if (runs is null)
        {
            // A gap: this side has no line where the other has one. The hatched, numberless row
            // holds the other pane's added or removed line in place opposite it.
            paragraph.Inlines.Add(Gutter(lineNumber, null));
            paragraph.SetResourceReference(TextElement.BackgroundProperty, "HatchBrush");
            paragraph.Inlines.Add(new Run(string.Empty));
            return paragraph;
        }

        var lineBrush = row.Kind switch
        {
            DiffKind.Unchanged => null,
            DiffKind.Removed => "DiffRemovedBg",
            DiffKind.Added => "DiffAddedBg",
            _ => side == DiffSide.Left ? "DiffRemovedBg" : "DiffAddedBg"
        };

        // A changed line is marked in the gutter as well as by its colour: − where it went, + where it came.
        paragraph.Inlines.Add(Gutter(lineNumber, lineBrush is null ? null : side));

        if (lineBrush is null)
        {
            paragraph.SetResourceReference(TextElement.ForegroundProperty, MutedBrush);
        }
        else
        {
            paragraph.SetResourceReference(TextElement.BackgroundProperty, lineBrush);
        }

        var wordBrush = side == DiffSide.Left ? "DiffRemovedWord" : "DiffAddedWord";

        foreach (var part in runs)
        {
            var run = new Run(part.Text);
            if (part.Changed && row.Kind != DiffKind.Unchanged) run.SetResourceReference(TextElement.BackgroundProperty, wordBrush);
            paragraph.Inlines.Add(run);
        }

        return paragraph;
    }

    /// <summary>
    /// The line number, and − or + on a changed line, as UI elements rather than text so that
    /// selecting and copying lines takes only the value, never the gutter beside it.
    /// </summary>
    /// <param name="changed">The side a changed line is on - − on the left, + on the right - or null for an unchanged line or a gap.</param>
    private static InlineUIContainer Gutter(int? lineNumber, DiffSide? changed)
    {
        var number = new TextBlock
        {
            Text = lineNumber?.ToString() ?? string.Empty,
            Width = NumberWidth,
            Padding = new Thickness(0, 0, 6, 0),
            TextAlignment = TextAlignment.Right,
            FontSize = 11
        };
        number.SetResourceReference(TextBlock.ForegroundProperty, MutedBrush);

        var marker = new TextBlock
        {
            Text = Marker(changed),
            Width = MarkerWidth,
            TextAlignment = TextAlignment.Center,
            FontWeight = FontWeights.SemiBold
        };
        marker.SetResourceReference(TextBlock.ForegroundProperty, changed == DiffSide.Left ? "Red" : "Green");

        var gutter = new StackPanel { Orientation = Orientation.Horizontal, IsHitTestVisible = false };
        gutter.Children.Add(number);
        gutter.Children.Add(marker);

        return new InlineUIContainer(gutter) { BaselineAlignment = BaselineAlignment.TextBottom };
    }

    /// <summary>What the gutter marks a line with: − for a line removed or changed from, + for one added or changed to.</summary>
    internal static string Marker(DiffSide? changed) => changed switch
    {
        DiffSide.Left => "−",
        DiffSide.Right => "+",
        _ => string.Empty
    };
}
