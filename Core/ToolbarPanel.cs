using System.Windows;
using System.Windows.Controls;

namespace PPObjectSearch.Core;

/// <summary>
/// A toolbar row that wraps rather than clips: children go left to right, a child that does not fit
/// starts a new row, and a child marked <see cref="FillProperty"/> - the search box - takes whatever
/// width its row has left, never less than its own MinWidth. Put the search box first, so it is the
/// one thing that never moves to a second row.
/// </summary>
public sealed class ToolbarPanel : Panel
{
    public static readonly DependencyProperty SpacingProperty = DependencyProperty.Register(
        nameof(Spacing), typeof(double), typeof(ToolbarPanel),
        new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    public static readonly DependencyProperty RowSpacingProperty = DependencyProperty.Register(
        nameof(RowSpacing), typeof(double), typeof(ToolbarPanel),
        new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>Marks the child that stretches across what its row has left.</summary>
    public static readonly DependencyProperty FillProperty = DependencyProperty.RegisterAttached(
        "Fill", typeof(bool), typeof(ToolbarPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsParentMeasure));

    public static bool GetFill(DependencyObject element) => (bool)element.GetValue(FillProperty);
    public static void SetFill(DependencyObject element, bool value) => element.SetValue(FillProperty, value);

    /// <summary>The gap between two children in a row.</summary>
    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    /// <summary>The gap between rows, once the toolbar wraps.</summary>
    public double RowSpacing
    {
        get => (double)GetValue(RowSpacingProperty);
        set => SetValue(RowSpacingProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
        }

        var rows = Rows(availableSize.Width);
        if (rows.Count == 0) return new Size(0, 0);

        var width = double.IsInfinity(availableSize.Width) ? rows.Max(r => r.Width) : availableSize.Width;
        return new Size(width, TotalHeight(rows));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var y = 0.0;
        foreach (var row in Rows(finalSize.Width))
        {
            var spare = Math.Max(0, finalSize.Width - row.Width);
            var x = 0.0;
            foreach (var child in row.Children)
            {
                var width = Natural(child) + (GetFill(child) ? spare : 0);
                child.Arrange(new Rect(x, y + (row.Height - child.DesiredSize.Height) / 2, width, child.DesiredSize.Height));
                x += width + Spacing;
            }

            y += row.Height + RowSpacing;
        }

        return finalSize;
    }

    /// <summary>A child's width before any fill: a fill child asks only for its MinWidth.</summary>
    private static double Natural(UIElement child) =>
        GetFill(child) && child is FrameworkElement { MinWidth: > 0 } element ? element.MinWidth : child.DesiredSize.Width;

    private double TotalHeight(List<Row> rows) =>
        rows.Count == 0 ? 0 : rows.Sum(r => r.Height) + RowSpacing * (rows.Count - 1);

    /// <summary>The children, visible ones only, broken into rows no wider than <paramref name="width"/>.</summary>
    private List<Row> Rows(double width)
    {
        var rows = new List<Row>();
        Row? row = null;
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;

            var natural = Natural(child);
            if (row is null || (row.Children.Count > 0 && row.Width + Spacing + natural > width))
            {
                row = new Row();
                rows.Add(row);
            }

            row.Width += (row.Children.Count > 0 ? Spacing : 0) + natural;
            row.Height = Math.Max(row.Height, child.DesiredSize.Height);
            row.Children.Add(child);
        }

        return rows;
    }

    private sealed class Row
    {
        public List<UIElement> Children { get; } = [];
        public double Width { get; set; }
        public double Height { get; set; }
    }
}
