using System.Windows;
using System.Windows.Controls;
using PPObjectSearch.Core;

namespace PPObjectSearch.Tests.CoreAndModels;

/// <summary>The toolbar row that wraps its filters below the search box instead of clipping them.</summary>
public class ToolbarPanelTests
{
    /// <summary>WPF elements need an STA thread.</summary>
    private static void OnSta(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }

    private static (ToolbarPanel Panel, TextBox Search, Border[] Filters) Toolbar(double width)
    {
        var search = new TextBox { MinWidth = 240, Height = 30 };
        ToolbarPanel.SetFill(search, true);
        var filters = new[] { new Border { Width = 200, Height = 28 }, new Border { Width = 150, Height = 28 } };
        var panel = new ToolbarPanel { Spacing = 8, RowSpacing = 8 };
        panel.Children.Add(search);
        foreach (var filter in filters) panel.Children.Add(filter);

        panel.Measure(new Size(width, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
        return (panel, search, filters);
    }

    [Fact]
    public void In_a_wide_row_the_search_box_takes_what_the_filters_leave() => OnSta(() =>
    {
        var (panel, search, filters) = Toolbar(1000);

        Assert.Equal(30, panel.DesiredSize.Height);
        Assert.Equal(1000 - 200 - 150 - 16, search.RenderSize.Width);
        Assert.Equal(1000 - 150, filters[1].TranslatePoint(new Point(), panel).X);
    });

    [Fact]
    public void In_a_narrow_row_the_filters_wrap_below_and_the_search_box_keeps_the_first_row() => OnSta(() =>
    {
        var (panel, search, filters) = Toolbar(500);

        Assert.Equal(500 - 200 - 8, search.RenderSize.Width);
        Assert.Equal(1, filters[0].TranslatePoint(new Point(), panel).Y, 1); // centred in a 30px row
        Assert.Equal(38, filters[1].TranslatePoint(new Point(), panel).Y, 1);
        Assert.Equal(30 + 8 + 28, panel.DesiredSize.Height);
    });

    [Fact]
    public void A_collapsed_child_takes_no_room() => OnSta(() =>
    {
        var search = new TextBox { MinWidth = 240 };
        ToolbarPanel.SetFill(search, true);
        var panel = new ToolbarPanel();
        panel.Children.Add(new Border { Width = 100, Height = 20, Visibility = Visibility.Collapsed });
        panel.Children.Add(search);

        panel.Measure(new Size(300, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, 300, panel.DesiredSize.Height));

        Assert.Equal(300, search.RenderSize.Width);
    });
}
