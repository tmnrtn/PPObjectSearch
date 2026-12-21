using PPObjectSearch.ViewModels;

namespace PPObjectSearch.Tests.ViewModels;

/// <summary>More than one solution listed on the main screen: the picked one and others beside it.</summary>
public class EnvironmentSessionSolutionsTests
{
    /// <summary>Default, ECT Core and ECT Portal, with the form both of them hold.</summary>
    private static (FakeEnvironment Env, Guid Core, Guid Portal) TwoSolutions()
    {
        var env = new FakeEnvironment();
        var fallback = env.AddSolution("Default Solution", "Default");
        var core = env.AddSolution("ECT Core", "ect_core");
        var portal = env.AddSolution("ECT Portal", "ect_portal");
        env.AddComponent(fallback, 1, "account", "Account");
        env.AddComponent(core, 61, "new_core.js");
        env.AddComponent(portal, 61, "new_portal.js");
        var shared = Guid.NewGuid();
        env.AddComponent(core, 60, "Case main", objectId: shared);
        env.AddComponent(portal, 60, "Case main", objectId: shared);
        return (env, core, portal);
    }

    private static Task Loaded(EnvironmentSessionViewModel session) =>
        EnvironmentSessionThread.Until(() => !session.IsBusy, "the load");

    [Fact]
    public Task Solutions_ticked_beside_the_picked_one_list_each_object_once() => EnvironmentSessionThread.Run(async () =>
    {
        var (env, _, _) = TwoSolutions();
        var session = await env.ConnectedAsync(solution: "ect_core");
        await Loaded(session);

        session.SetMoreSolutions(session.Solutions.Where(s => s.UniqueName == "ect_portal"));
        await Loaded(session);

        Assert.True(session.ShowsSeveralSolutions);
        Assert.Equal("ECT Core and 1 more", session.ShownSolutionsLabel);
        Assert.Equal(["Case main", "new_core.js", "new_portal.js"], session.Items.Select(i => i.Name).Order());
        Assert.Equal("ECT Core, ECT Portal", session.Items.Single(i => i.Name == "Case main").InSolutions);
        Assert.Equal("ECT Portal", session.Items.Single(i => i.Name == "new_portal.js").InSolutions);
        Assert.StartsWith("Loaded 3 objects from 'ECT Core and 1 more'", session.Status);
        Assert.Equal(["ect_portal"], session.ToState().MoreSolutions);
        Assert.Equal("+1", session.MoreSolutionsLabel);
    });

    [Fact]
    public Task The_solutions_listed_beside_it_come_back_with_the_tab() => EnvironmentSessionThread.Run(async () =>
    {
        var (env, _, _) = TwoSolutions();
        var session = env.Session(solution: "ect_core", moreSolutions: ["ect_portal", "gone_since"]);
        await session.ConnectAsync();
        await Loaded(session);

        Assert.Equal(["ECT Core", "ECT Portal"], session.ShownSolutions.Select(s => s.FriendlyName));
        Assert.Equal(3, session.Items.Count);
    });

    [Fact]
    public Task Picking_a_listed_solution_takes_it_off_the_list_beside_it() => EnvironmentSessionThread.Run(async () =>
    {
        var (env, _, _) = TwoSolutions();
        var session = await env.ConnectedAsync(solution: "ect_core");
        await Loaded(session);
        session.SetMoreSolutions(session.Solutions.Where(s => s.UniqueName == "ect_portal"));
        await Loaded(session);

        session.SelectedSolution = session.Solutions.Single(s => s.UniqueName == "ect_portal");
        await Loaded(session);

        Assert.False(session.ShowsSeveralSolutions);
        Assert.Equal(["Case main", "new_portal.js"], session.Items.Select(i => i.Name).Order());
        Assert.Null(session.Items.Single(i => i.Name == "Case main").InSolutions);
    });

    [Fact]
    public Task The_default_solution_lists_alone() => EnvironmentSessionThread.Run(async () =>
    {
        var (env, _, _) = TwoSolutions();
        var session = await env.ConnectedAsync(solution: "ect_core");
        await Loaded(session);
        session.SetMoreSolutions(session.Solutions.Where(s => s.UniqueName == "ect_portal"));
        await Loaded(session);

        session.SelectedSolution = session.Solutions.Single(s => s.IsDefaultSolution);
        await Loaded(session);

        Assert.False(session.CanAddSolutions);
        Assert.False(session.ShowsSeveralSolutions);
        Assert.Null(session.ToState().MoreSolutions);
    });

    [Fact]
    public Task The_popup_offers_every_other_solution_and_Show_lists_the_ticked_ones() => EnvironmentSessionThread.Run(async () =>
    {
        var (env, _, _) = TwoSolutions();
        var session = await env.ConnectedAsync(solution: "ect_core");
        await Loaded(session);

        session.IsMoreSolutionsOpen = true;

        var choice = Assert.Single(session.MoreSolutionChoices);
        Assert.Equal("ect_portal", choice.Solution.UniqueName);
        Assert.False(choice.IsChosen);

        choice.IsChosen = true;
        session.ApplyMoreSolutionsCommand.Execute(null);
        await Loaded(session);

        Assert.False(session.IsMoreSolutionsOpen);
        Assert.Equal(3, session.Items.Count);

        session.ClearMoreSolutionsCommand.Execute(null);
        await Loaded(session);

        Assert.Equal(2, session.Items.Count);
    });
}
