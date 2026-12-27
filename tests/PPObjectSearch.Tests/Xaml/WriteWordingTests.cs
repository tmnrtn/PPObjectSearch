using System.IO;

namespace PPObjectSearch.Tests.Xaml;

/// <summary>
/// The writing windows' words: a write has one name from the button to the dialog it opens, Stop
/// says when it takes effect, and a screen is titled as the sidebar names it.
/// </summary>
public class WriteWordingTests
{
    private static string FindRoot([System.Runtime.CompilerServices.CallerFilePath] string here = "")
    {
        for (var dir = new DirectoryInfo(Path.GetDirectoryName(here)!); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "PPObjectSearch.slnx"))) return dir.FullName;
        }

        throw new InvalidOperationException("The repository root (PPObjectSearch.slnx) was not found.");
    }

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([FindRoot(), .. path]));

    [Fact]
    public void Compare_data_is_titled_as_the_sidebar_names_it()
    {
        var view = Read("Views", "ReferenceDataCompareView.xaml");

        Assert.Contains("ScreenTitle=\"Compare data\"", view);
    }

    [Theory]
    [InlineData("ReconcileWindow.xaml")]
    [InlineData("MembershipApplyWindow.xaml")]
    public void Stop_says_when_it_takes_effect(string window)
    {
        var xaml = Read("Views", window);

        Assert.Contains("Content=\"Stop after this change\"", xaml);
        Assert.DoesNotContain("Content=\"Stop\"", xaml);
        Assert.Contains("Content=\"Retry failed\"", xaml);
    }

    [Fact]
    public void Every_write_screen_says_where_it_writes_beside_the_writes_tag()
    {
        foreach (var view in new[] { "ReferenceDataCompareView.xaml", "QueueSyncView.xaml", "EntraTeamSyncView.xaml" })
        {
            Assert.Contains("StringFormat=Change in {0}", Read("Views", view));
        }
    }

    [Fact]
    public void The_write_confirmation_does_not_say_it_asks_while_asking()
    {
        var xaml = Read("Views", "WriteConfirmWindow.xaml");

        Assert.DoesNotContain("Asks first", xaml);
        Assert.Contains("The change is recorded in the run log.", xaml);
    }

    [Fact]
    public void Compare_is_compare_datas_f5()
    {
        var xaml = Read("Views", "ReferenceDataCompareView.xaml");

        Assert.Contains("AutomationProperties.AcceleratorKey=\"F5\" ToolTip=\"Compare (F5)\"", xaml);
    }
}
