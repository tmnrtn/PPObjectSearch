using System.IO;
using System.Xml.Linq;

namespace PPObjectSearch.Tests.Xaml;

/// <summary>
/// A list whose rows open on a double-click opens them on Enter too: a DataGrid's own Enter moves
/// down a row, so without a binding of its own the keyboard cannot open what the mouse can.
/// </summary>
public class EnterOpensTests
{
    private static readonly HashSet<string> Lists = new(StringComparer.Ordinal) { "DataGrid", "ListBox", "ListView", "TreeView" };

    /// <summary>
    /// Lists that open on a double-click without an Enter of their own. The command palette's
    /// results open on Enter from its search box, which keeps the focus. The reference data
    /// compare's tables belong to another change, which is to add Enter there and take it off here.
    /// </summary>
    private static readonly HashSet<string> Exempt = new(StringComparer.Ordinal)
    {
        "CommandPaletteWindow.xaml: ResultList",
        "ReferenceDataCompareView.xaml: ListBox of {Binding Entities}"
    };

    private static string FindRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(here)!); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PPObjectSearch.slnx"))) return dir.FullName;
        }

        throw new InvalidOperationException("The repository root (PPObjectSearch.slnx) was not found.");
    }

    [Fact]
    public void Every_list_that_opens_on_double_click_opens_on_Enter()
    {
        var missing = Directory.EnumerateFiles(Path.Combine(FindRoot(), "Views"), "*.xaml")
            .SelectMany(f => ListsWithoutEnter(XDocument.Load(f, LoadOptions.SetLineInfo)).Select(name => $"{Path.GetFileName(f)}: {name}"))
            .Where(entry => !Exempt.Contains(entry))
            .ToList();

        Assert.True(missing.Count == 0, string.Join(Environment.NewLine, missing.Prepend("Opens on a double-click but not on Enter:")));
    }

    [Fact]
    public void The_check_finds_a_grid_that_opens_on_double_click_alone()
    {
        const string xaml = """
            <Grid xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                  xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">
                <DataGrid x:Name="Opens" MouseDoubleClick="OnOpen" />
                <DataGrid x:Name="Both">
                    <DataGrid.InputBindings>
                        <MouseBinding Gesture="LeftDoubleClick" Command="{Binding OpenCommand}" />
                        <KeyBinding Key="Enter" Command="{Binding OpenCommand}" />
                    </DataGrid.InputBindings>
                </DataGrid>
                <ListBox x:Name="Keys" MouseDoubleClick="OnOpen" PreviewKeyDown="OnKey" />
            </Grid>
            """;

        Assert.Equal(["Opens"], ListsWithoutEnter(XDocument.Parse(xaml)));
    }

    /// <summary>The lists in a file that open on a double-click with nothing on Enter, by name or by what they list.</summary>
    private static IEnumerable<string> ListsWithoutEnter(XDocument document) =>
        document.Descendants()
            .Where(OpensOnDoubleClick)
            .Select(ListOf)
            .OfType<XElement>()
            .Distinct()
            .Where(list => !OpensOnEnter(list))
            .Select(Name);

    private static bool OpensOnDoubleClick(XElement element) =>
        element.Attribute("MouseDoubleClick") is not null ||
        (element.Name.LocalName == "MouseBinding" &&
         ((string?)element.Attribute("Gesture") ?? (string?)element.Attribute("MouseAction")) == "LeftDoubleClick") ||
        (element.Name.LocalName == "EventSetter" && (string?)element.Attribute("Event") == "MouseDoubleClick");

    private static XElement? ListOf(XElement element) =>
        element.AncestorsAndSelf().FirstOrDefault(e => Lists.Contains(e.Name.LocalName));

    private static bool OpensOnEnter(XElement list) =>
        list.Attribute("PreviewKeyDown") is not null || list.Attribute("KeyDown") is not null ||
        list.Descendants().Any(e =>
            (e.Name.LocalName == "KeyBinding" &&
             ((string?)e.Attribute("Key") ?? (string?)e.Attribute("Gesture")) is "Enter" or "Return") ||
            (e.Name.LocalName == "EventSetter" && (string?)e.Attribute("Event") is "PreviewKeyDown" or "KeyDown"));

    private static string Name(XElement list)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return (string?)list.Attribute(x + "Name") ?? (string?)list.Attribute("Name") ??
               (string?)list.Attribute("AutomationProperties.Name") ??
               ((string?)list.Attribute("ItemsSource") is { } source ? $"{list.Name.LocalName} of {source}" : list.Name.LocalName);
    }
}
