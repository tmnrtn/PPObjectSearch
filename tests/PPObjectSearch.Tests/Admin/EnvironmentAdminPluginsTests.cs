using System.Net.Http;
using System.Text.Json;
using PPObjectSearch.Services;
using PPObjectSearch.Tests.Infrastructure;
using PPObjectSearch.ViewModels;
using static PPObjectSearch.Tests.Dataverse.PluginRegistrationTests;

namespace PPObjectSearch.Tests.Admin;

/// <summary>
/// Environment admin's Plug-ins tab: the registration tree, its filters, the detail pane and the
/// links out of it. The data and the tree itself are covered by PluginRegistrationTests.
/// </summary>
public class EnvironmentAdminPluginsTests
{
    private static FakeHttpHandler WithUsers(Task? hold = null) => Handler(hold)
        .OnJson(HttpMethod.Get, "systemusers?", JsonSerializer.Serialize(new
        {
            value = new[]
            {
                new Dictionary<string, object?>
                {
                    ["systemuserid"] = Integration, ["fullname"] = "Integration User", ["isdisabled"] = false, ["accessmode"] = 0
                }
            }
        }))
        .OnJson(HttpMethod.Get, "", JsonSerializer.Serialize(new { value = Array.Empty<object>() }));

    private static EnvironmentAdminViewModel Admin(FakeHttpHandler? handler = null) =>
        new(AdminSessions.Disconnected(), Fakes.Dataverse(handler ?? WithUsers()), AdminTab.Plugins);

    private static Task Settle(EnvironmentAdminViewModel admin) => admin.Work.WhenIdleAsync();

    [Fact]
    public void The_plugins_tab_is_named_for_back_and_forward()
    {
        Assert.Equal("Plug-ins", new AdminLocation(AdminTab.Plugins, null, null).Description);
    }

    [Fact]
    public void The_plugins_tab_reads_assemblies_by_assembly_with_microsofts_hidden() => AdminUiThread.Run(async () =>
    {
        var admin = Admin();
        var plugins = admin.Plugins;

        await admin.LoadAsync();

        Assert.Same(plugins, admin.Pane(AdminTab.Plugins));
        Assert.False(plugins.ShowMicrosoft);
        Assert.Equal(["Contoso.Plugins", "Orders webhook"], plugins.Roots.Select(r => r.Title));
        Assert.Equal((4, 3, 1), (plugins.CountAll, plugins.CountEnabled, plugins.CountDisabled));
        Assert.Equal("Showing 4 steps", plugins.ShowingSummary);
        Assert.Equal("Showing your 4 steps. Microsoft's own registrations aren't read yet: there are thousands, so reading them takes a while.", plugins.Notice);
        Assert.Equal("Read Microsoft's too", plugins.NoticeAction);
        Assert.False(plugins.HasMicrosofts);
        Assert.StartsWith("Read 4 steps", plugins.Status);

        // Microsoft's are read the first time they are asked for - from the notice.
        plugins.NoticeCommand.Execute(null);
        await Settle(admin);
        Assert.True(plugins.ShowMicrosoft);
        Assert.True(plugins.HasMicrosofts);
        Assert.Equal("", plugins.Notice);
        Assert.Equal(5, plugins.CountAll);
        Assert.Contains(plugins.Roots, r => r.Title == "Microsoft.Crm.ObjectModel");
    });

    [Fact]
    public void Microsofts_are_read_whole_once_and_only_when_asked_for() => AdminUiThread.Run(async () =>
    {
        var handler = WithUsers();
        var admin = Admin(handler);
        var plugins = admin.Plugins;
        int FullStepReads() => handler.Requests.Count(r => r.Url.Contains("sdkmessageprocessingsteps?") && !r.Url.Contains("$filter="));

        await admin.LoadAsync();
        Assert.Equal(0, FullStepReads());

        plugins.ShowMicrosoft = true;
        await Settle(admin);
        plugins.ShowMicrosoft = false;
        plugins.ShowMicrosoft = true;
        await Settle(admin);

        Assert.Equal(1, FullStepReads());
        Assert.Contains(plugins.Roots, r => r.Title == "Microsoft.Crm.ObjectModel");

        // Unticked, the steps already read are hidden, not read again.
        plugins.ShowMicrosoft = false;
        Assert.Equal(4, plugins.CountAll);
        Assert.Equal(1, FullStepReads());
    });

    [Fact]
    public void Ticking_microsofts_while_the_quick_read_runs_reads_them_all() => AdminUiThread.Run(async () =>
    {
        var hold = new TaskCompletionSource();
        var admin = Admin(WithUsers(hold.Task));
        var plugins = admin.Plugins;

        var load = admin.LoadAsync();
        Assert.True(plugins.IsBusy);
        plugins.ShowMicrosoft = true;
        hold.SetResult();
        await load;
        await Settle(admin);

        Assert.Equal(5, plugins.CountAll);
        Assert.Contains(plugins.Roots, r => r.Title == "Microsoft.Crm.ObjectModel");
    });

    [Fact]
    public void Selecting_a_step_shows_its_registration_and_images() => AdminUiThread.Run(async () =>
    {
        var admin = Admin();
        await admin.LoadAsync();
        var plugins = admin.Plugins;

        plugins.SelectById(UpdateAccount);

        var detail = Assert.IsType<PluginStepDetail>(plugins.Detail);
        Assert.Equal("Contoso.Plugins.AccountPlugin", detail.HandlerShown);
        Assert.Equal("Contoso.Plugins", detail.Assembly!.Name);
        Assert.Equal(PreImage, Assert.Single(detail.Images).Id);

        // Its parents opened so the tree shows it.
        var node = plugins.SelectedNode!;
        Assert.True(node.IsSelected);
        Assert.True(node.Parent!.IsExpanded);
        Assert.True(node.Parent!.Parent!.IsExpanded);

        Assert.Equal((92, UpdateAccount), (plugins.DetailsTarget()!.ComponentType, plugins.DetailsTarget()!.ObjectId));
        Assert.True(plugins.ShowUserCommand.CanExecute(null));
    });

    [Fact]
    public void Each_kind_of_node_has_its_own_detail() => AdminUiThread.Run(async () =>
    {
        var admin = Admin();
        await admin.LoadAsync();
        var plugins = admin.Plugins;

        plugins.SelectById(ContosoAssembly);
        var assembly = Assert.IsType<PluginAssemblyDetail>(plugins.Detail);
        Assert.Equal((2, 3, 1), (assembly.TypeCount, assembly.StepCount, assembly.DisabledCount));
        Assert.Equal(91, plugins.DetailsTarget()!.ComponentType);

        plugins.SelectById(AccountPlugin);
        Assert.Equal(2, Assert.IsType<PluginTypeDetail>(plugins.Detail).StepCount);
        Assert.Equal(90, plugins.DetailsTarget()!.ComponentType);

        plugins.SelectById(PreImage);
        Assert.Equal(UpdateAccount, Assert.IsType<PluginImageDetail>(plugins.Detail).Step!.Id);
        Assert.Equal(92, plugins.DetailsTarget()!.ComponentType);

        // A webhook step has no plug-in details to open.
        plugins.SelectById(WebhookStep);
        Assert.Equal("Service endpoint", Assert.IsType<PluginStepDetail>(plugins.Detail).HandlerKindShown);
        Assert.Null(plugins.DetailsTarget());
        Assert.False(plugins.OpenDetailsCommand.CanExecute(null));
    });

    [Fact]
    public void Arranging_by_table_shows_groups_and_keeps_the_selected_step() => AdminUiThread.Run(async () =>
    {
        var admin = Admin();
        await admin.LoadAsync();
        var plugins = admin.Plugins;
        plugins.SelectById(UpdateAccount);

        plugins.Grouping = PluginTreeGrouping.Table;

        Assert.Equal(["account", "contact"], plugins.Roots.Select(r => r.Title));
        Assert.Equal(UpdateAccount, plugins.SelectedNode!.Id);
        Assert.Equal("table:account/message:Update", plugins.SelectedNode.Parent!.Key);

        plugins.SelectById(Guid.Empty); // nothing with that id: the selection stays
        Assert.Equal(UpdateAccount, plugins.SelectedNode!.Id);

        var message = plugins.Roots[0].Children[1];
        message.IsSelected = true;
        var group = Assert.IsType<PluginGroupDetail>(plugins.Detail);
        Assert.Equal((2, 2, 0), (group.StepCount, group.AsyncCount, group.SyncCount));
        Assert.Null(plugins.DetailsTarget());
    });

    [Fact]
    public void What_the_user_opens_stays_open_across_a_filter_change() => AdminUiThread.Run(async () =>
    {
        var admin = Admin();
        await admin.LoadAsync();
        var plugins = admin.Plugins;

        plugins.Roots[0].IsExpanded = true;
        plugins.StateFilter = PluginStepStateFilter.Enabled;
        Assert.True(plugins.Roots[0].IsExpanded);
        Assert.False(plugins.Roots[0].Children[0].IsExpanded);

        // A search opens everything down to the steps; clearing it goes back to what was open.
        plugins.SearchText = "accountnumber";
        Assert.All(plugins.Roots[0].SelfAndDescendants().Where(n => n.Kind != PluginNodeKind.Step), n => Assert.True(n.IsExpanded));
        plugins.SearchText = string.Empty;
        Assert.False(plugins.Roots[0].Children[0].IsExpanded);
    });

    [Fact]
    public void Showing_a_microsoft_step_turns_microsofts_on_and_clears_the_filters() => AdminUiThread.Run(async () =>
    {
        var admin = Admin();
        await admin.LoadAsync();
        var plugins = admin.Plugins;
        plugins.ShowMicrosoft = true;
        await Settle(admin);
        plugins.ShowMicrosoft = false;
        plugins.SearchText = "contact";
        plugins.StateFilter = PluginStepStateFilter.Disabled;

        plugins.SelectById(SystemStep);

        Assert.True(plugins.ShowMicrosoft);
        Assert.Equal(PluginStepStateFilter.All, plugins.StateFilter);
        Assert.Equal(string.Empty, plugins.SearchText);
        Assert.Equal(SystemStep, plugins.SelectedNode!.Id);
    });

    [Fact]
    public void A_steps_impersonated_user_opens_on_the_users_tab_and_back_returns() => AdminUiThread.Run(async () =>
    {
        var admin = Admin();
        await admin.LoadAsync();
        admin.Plugins.SelectById(UpdateAccount);

        admin.Plugins.ShowUserCommand.Execute(null);
        await Settle(admin);

        Assert.Equal(AdminTab.Users, admin.SelectedTab);
        Assert.Equal(Integration, admin.Users.SelectedUser!.SystemUserId);

        admin.BackCommand.Execute(null);
        await Settle(admin);
        Assert.Equal(AdminTab.Plugins, admin.SelectedTab);
        Assert.Equal(UpdateAccount, admin.Plugins.SelectedNode!.Id);
    });

    [Fact]
    public void Export_writes_the_steps_shown() => AdminUiThread.Run(async () =>
    {
        var admin = Admin();
        await admin.LoadAsync();
        admin.Plugins.SearchText = "account";

        var lines = admin.Plugins.CsvLines();

        Assert.StartsWith("Assembly,Handler,Step,Message,Table", lines[0]);
        var update = Assert.Single(lines, l => l.Contains(UpdateAccount.ToString()));
        Assert.Contains("Contoso.Plugins.AccountPlugin", update);
        Assert.Contains("\"accountnumber, name\"", update);
        Assert.Contains("PreImage (PreImage: name, ownerid)", update);
        Assert.Contains(lines, l => l.Contains("(service endpoint)") && l.Contains(WebhookStep.ToString()));
        Assert.Equal("plugin-steps", admin.Plugins.ExportName);
    });
}
