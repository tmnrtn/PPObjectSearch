using PPObjectSearch.Models;
using PPObjectSearch.ViewModels;

namespace PPObjectSearch.Tests.Services;

/// <summary>Several solutions' components as one list on the main screen.</summary>
public class SolutionMergeTests
{
    private static SolutionInfo Solution(string name) =>
        new() { SolutionId = Guid.NewGuid(), UniqueName = name.ToLowerInvariant().Replace(' ', '_'), FriendlyName = name };

    private static SolutionComponentItem Item(string name, int type, Guid id) =>
        new() { Name = name, ComponentTypeName = "Type " + type, ComponentType = type, ObjectId = id };

    [Fact]
    public void An_object_in_several_solutions_is_listed_once_naming_each()
    {
        var core = Solution("ECT Core");
        var portal = Solution("ECT Portal");
        var shared = Guid.NewGuid();

        var merged = EnvironmentSessionViewModel.MergeSolutions(
        [
            (core, [Item("Case main", 60, shared), Item("core.js", 61, Guid.NewGuid())]),
            (portal, [Item("Case main", 60, shared), Item("portal.js", 61, Guid.NewGuid())])
        ]);

        Assert.Equal(["Case main", "core.js", "portal.js"], merged.Select(m => m.Item.Name));
        Assert.Equal("ECT Core, ECT Portal", merged[0].Item.InSolutions);
        Assert.Same(core, merged[0].From);
        Assert.Same(portal, merged[2].From);
        Assert.Equal("ECT Portal", merged[2].Item.InSolutions);
    }

    [Fact]
    public void One_solution_names_none()
    {
        var core = Solution("ECT Core");

        var merged = EnvironmentSessionViewModel.MergeSolutions([(core, [Item("core.js", 61, Guid.NewGuid())])]);

        Assert.Null(Assert.Single(merged).Item.InSolutions);
    }

    [Fact]
    public void The_same_id_as_another_type_is_another_object()
    {
        var id = Guid.NewGuid();

        var merged = EnvironmentSessionViewModel.MergeSolutions(
            [(Solution("A"), [Item("x", 1, id)]), (Solution("B"), [Item("y", 2, id)])]);

        Assert.Equal(2, merged.Count);
    }
}
