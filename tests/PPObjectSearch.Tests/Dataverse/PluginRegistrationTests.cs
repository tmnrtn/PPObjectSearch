using System.Net.Http;
using System.Text.Json;
using PPObjectSearch.Models;
using PPObjectSearch.Services;
using PPObjectSearch.Tests.Infrastructure;

namespace PPObjectSearch.Tests.Dataverse;

/// <summary>
/// The plug-in registrations behind Environment admin's Plug-ins tab: what is read for each
/// assembly, type, step and image, and how the tree arranges and filters them.
/// </summary>
public class PluginRegistrationTests
{
    private const string Fv = "@OData.Community.Display.V1.FormattedValue";
    private const string Lt = "@Microsoft.Dynamics.CRM.lookuplogicalname";

    internal static readonly Guid ContosoAssembly = Guid.Parse("91000000-0000-0000-0000-000000000001");
    internal static readonly Guid MicrosoftAssembly = Guid.Parse("91000000-0000-0000-0000-000000000002");
    internal static readonly Guid AccountPlugin = Guid.Parse("90000000-0000-0000-0000-000000000001");
    internal static readonly Guid ContactPlugin = Guid.Parse("90000000-0000-0000-0000-000000000002");
    internal static readonly Guid MicrosoftType = Guid.Parse("90000000-0000-0000-0000-000000000003");
    internal static readonly Guid UpdateAccount = Guid.Parse("92000000-0000-0000-0000-000000000001");
    internal static readonly Guid CreateAccount = Guid.Parse("92000000-0000-0000-0000-000000000002");
    internal static readonly Guid UpdateContact = Guid.Parse("92000000-0000-0000-0000-000000000003");
    internal static readonly Guid SystemStep = Guid.Parse("92000000-0000-0000-0000-000000000004");
    internal static readonly Guid WebhookStep = Guid.Parse("92000000-0000-0000-0000-000000000005");
    internal static readonly Guid PreImage = Guid.Parse("93000000-0000-0000-0000-000000000001");
    internal static readonly Guid Webhook = Guid.Parse("95000000-0000-0000-0000-000000000001");
    internal static readonly Guid Integration = Guid.Parse("11111111-0000-0000-0000-000000000001");

    /// <summary>
    /// Every registration, served as Dataverse would: a request with a $filter gets only the rows
    /// whose lookup it names, so the quick read is tested against what it really asks for. Until
    /// <paramref name="hold"/> completes, the assemblies are not answered.
    /// </summary>
    internal static FakeHttpHandler Handler(Task? hold = null) => new FakeHttpHandler()
        .Serve("pluginassemblies?", "pluginassemblyid", hold,
            new Dictionary<string, object?>
            {
                ["pluginassemblyid"] = ContosoAssembly, ["name"] = "Contoso.Plugins", ["version"] = "1.2.0.0", ["culture"] = "neutral",
                ["publickeytoken"] = "abc123", ["isolationmode"] = 2, ["isolationmode" + Fv] = "Sandbox",
                ["sourcetype"] = 0, ["sourcetype" + Fv] = "Database", ["ismanaged"] = false, ["customizationlevel"] = 1,
                ["_packageid_value"] = Guid.NewGuid(), ["_packageid_value" + Fv] = "contoso_Plugins"
            },
            new Dictionary<string, object?>
            {
                ["pluginassemblyid"] = MicrosoftAssembly, ["name"] = "Microsoft.Crm.ObjectModel", ["customizationlevel"] = 0, ["ismanaged"] = true
            })
        .Serve("plugintypes?", "_pluginassemblyid_value", null,
            Type(AccountPlugin, "Contoso.Plugins.AccountPlugin", ContosoAssembly, "Contoso.Plugins"),
            Type(ContactPlugin, "Contoso.Plugins.ContactPlugin", ContosoAssembly, "Contoso.Plugins"),
            Type(MicrosoftType, "Microsoft.Crm.ObjectModel.Thing", MicrosoftAssembly, "Microsoft.Crm.ObjectModel"))
        .Serve("sdkmessageprocessingsteps?", "_eventhandler_value", null,
            Step(UpdateAccount, "Contoso.Plugins.AccountPlugin: Update of account", "Update", "account", 40, "Post-operation", mode: 1,
                rank: 1, handler: AccountPlugin, filtering: "name,accountnumber", impersonating: Integration),
            Step(CreateAccount, "Contoso.Plugins.AccountPlugin: Create of account", "Create", "account", 20, "Pre-operation", mode: 0,
                rank: 1, handler: AccountPlugin),
            Step(UpdateContact, "Contoso.Plugins.ContactPlugin: Update of contact", "Update", "contact", 20, "Pre-operation", mode: 0,
                rank: 2, handler: ContactPlugin, enabled: false),
            Step(SystemStep, "ObjectModel step", "Update", "account", 30, "Main Operation", mode: 0, rank: 0, handler: MicrosoftType,
                level: 0),
            Step(WebhookStep, "Webhook: Update of account", "Update", "account", 40, "Post-operation", mode: 1, rank: 5,
                handler: Webhook, handlerKind: "serviceendpoint"))
        .Serve("sdkmessageprocessingstepimages?", "_sdkmessageprocessingstepid_value", null,
            new Dictionary<string, object?>
            {
                ["sdkmessageprocessingstepimageid"] = PreImage, ["name"] = "PreImage", ["entityalias"] = "pre",
                ["imagetype"] = 0, ["imagetype" + Fv] = "PreImage", ["attributes"] = "name,ownerid",
                ["messagepropertyname"] = "Target", ["_sdkmessageprocessingstepid_value"] = UpdateAccount
            })
        .Serve("serviceendpoints?", "serviceendpointid", null,
            new Dictionary<string, object?>
            {
                ["serviceendpointid"] = Webhook, ["name"] = "Orders webhook", ["contract"] = 8, ["contract" + Fv] = "Webhook",
                ["url"] = "https://contoso.example/hook"
            });

    private static Dictionary<string, object?> Type(Guid id, string name, Guid assembly, string assemblyName) => new()
    {
        ["plugintypeid"] = id, ["typename"] = name, ["friendlyname"] = Guid.NewGuid().ToString(),
        ["_pluginassemblyid_value"] = assembly, ["_pluginassemblyid_value" + Fv] = assemblyName, ["isworkflowactivity"] = false
    };

    private static Dictionary<string, object?> Step(Guid id, string name, string message, string table, int stage, string stageLabel,
        int mode, int rank, Guid handler, string? filtering = null, Guid? impersonating = null, bool enabled = true, int level = 1,
        string handlerKind = "plugintype") => new()
    {
        ["sdkmessageprocessingstepid"] = id, ["name"] = name, ["stage"] = stage, ["stage" + Fv] = stageLabel,
        ["mode"] = mode, ["mode" + Fv] = mode == 1 ? "Asynchronous" : "Synchronous", ["rank"] = rank,
        ["statecode"] = enabled ? 0 : 1, ["filteringattributes"] = filtering, ["customizationlevel"] = level,
        ["supporteddeployment"] = 0, ["supporteddeployment" + Fv] = "Server Only", ["asyncautodelete"] = mode == 1,
        ["_sdkmessageid_value"] = Guid.NewGuid(), ["_sdkmessageid_value" + Fv] = message,
        ["_eventhandler_value"] = handler, ["_eventhandler_value" + Fv] = name.Split(':')[0], ["_eventhandler_value" + Lt] = handlerKind,
        ["_impersonatinguserid_value"] = impersonating, ["_impersonatinguserid_value" + Fv] = impersonating is null ? null : "Integration User",
        ["sdkmessagefilterid"] = new Dictionary<string, object?> { ["primaryobjecttypecode"] = table, ["secondaryobjecttypecode"] = "none" }
    };

    private static async Task<PluginRegistrationIndex> Index() =>
        new(await Fakes.Dataverse(Handler()).GetPluginRegistrationsAsync());

    // ---------------------------------------------------------------- reading

    [Fact]
    public async Task Every_assembly_type_step_image_and_endpoint_is_read()
    {
        var handler = Handler();
        var set = await Fakes.Dataverse(handler).GetPluginRegistrationsAsync();

        Assert.Equal(2, set.Assemblies.Count);
        Assert.Equal(3, set.Types.Count);
        Assert.Equal(5, set.Steps.Count);
        Assert.Single(set.Images);
        Assert.Single(set.Endpoints);

        var assembly = set.Assemblies.Single(a => a.Id == ContosoAssembly);
        Assert.Equal(("1.2.0.0", "Sandbox", "Database", "contoso_Plugins"), (assembly.Version, assembly.Isolation, assembly.Source, assembly.Package));
        Assert.False(assembly.IsMicrosoft);
        Assert.True(set.Assemblies.Single(a => a.Id == MicrosoftAssembly).IsMicrosoft);

        // The step request asks for the handler's table, which only comes with every annotation.
        var stepRequest = handler.Requests.Single(r => r.Url.Contains("sdkmessageprocessingsteps?"));
        Assert.Contains("$expand=sdkmessagefilterid", stepRequest.Url);
    }

    [Fact]
    public async Task The_quick_read_asks_only_for_what_is_not_microsofts()
    {
        var handler = Handler();
        var set = await Fakes.Dataverse(handler).GetCustomPluginRegistrationsAsync();

        Assert.Equal([ContosoAssembly], set.Assemblies.Select(a => a.Id));
        Assert.Equal([AccountPlugin, ContactPlugin], set.Types.Select(t => t.Id).Order());
        Assert.Equal([UpdateAccount, CreateAccount, UpdateContact, WebhookStep], set.Steps.Select(s => s.Id).Order());
        Assert.Equal(PreImage, Assert.Single(set.Images).Id);
        Assert.Equal(Webhook, Assert.Single(set.Endpoints).Id);

        // Types by the custom assembly, steps by those types and the endpoint, images by those steps - never the lot.
        var urls = handler.Requests.Select(r => r.Url).ToList();
        var types = Assert.Single(urls, u => u.Contains("plugintypes?"));
        Assert.Contains($"_pluginassemblyid_value eq {ContosoAssembly}", types);
        Assert.DoesNotContain(MicrosoftAssembly.ToString(), types);

        var steps = Assert.Single(urls, u => u.Contains("sdkmessageprocessingsteps?"));
        Assert.Contains($"_eventhandler_value eq {AccountPlugin}", steps);
        Assert.Contains($"_eventhandler_value eq {Webhook}", steps);
        Assert.DoesNotContain(MicrosoftType.ToString(), steps);

        Assert.Contains($"_sdkmessageprocessingstepid_value eq {UpdateAccount}", Assert.Single(urls, u => u.Contains("sdkmessageprocessingstepimages?")));
    }

    [Fact]
    public async Task The_quick_read_asks_fifteen_ids_to_a_request_each_a_plain_get()
    {
        var assemblies = Enumerable.Range(1, 30).Select(i => new Dictionary<string, object?>
        {
            ["pluginassemblyid"] = Guid.NewGuid(), ["name"] = $"Contoso.Plugins{i}", ["customizationlevel"] = 1
        }).ToArray();
        var handler = new FakeHttpHandler()
            .Serve("pluginassemblies?", "pluginassemblyid", null, assemblies)
            .Serve("plugintypes?", "_pluginassemblyid_value", null)
            .Serve("serviceendpoints?", "serviceendpointid", null);

        var set = await Fakes.Dataverse(handler).GetCustomPluginRegistrationsAsync();

        Assert.Equal(30, set.Assemblies.Count);
        Assert.Equal(2, handler.Requests.Count(r => r.Url.Contains("plugintypes?")));
        Assert.All(handler.Requests, r => Assert.Equal(HttpMethod.Get, r.Method));
        // Nothing handles a step, so no step or image is asked for.
        Assert.DoesNotContain(handler.Requests, r => r.Url.Contains("sdkmessageprocessingstep"));
    }

    [Fact]
    public async Task Fifteen_handlers_still_fit_a_step_read_in_a_plain_get()
    {
        var types = Enumerable.Range(1, 15).Select(i => new Dictionary<string, object?>
        {
            ["plugintypeid"] = Guid.NewGuid(), ["typename"] = $"Contoso.Plugin{i}", ["_pluginassemblyid_value"] = ContosoAssembly
        }).ToArray();
        var handler = new FakeHttpHandler()
            .Serve("pluginassemblies?", "pluginassemblyid", null,
                new Dictionary<string, object?> { ["pluginassemblyid"] = ContosoAssembly, ["name"] = "Contoso.Plugins", ["customizationlevel"] = 1 })
            .Serve("plugintypes?", "_pluginassemblyid_value", null, types)
            .Serve("serviceendpoints?", "serviceendpointid", null)
            .Serve("sdkmessageprocessingsteps?", "_eventhandler_value", null);

        await Fakes.Dataverse(handler).GetCustomPluginRegistrationsAsync();

        var steps = Assert.Single(handler.Requests, r => r.Url.Contains("sdkmessageprocessingsteps?"));
        Assert.Equal(HttpMethod.Get, steps.Method);
        Assert.InRange(steps.Uri.AbsoluteUri.Length, 1, 1800);
    }

    [Fact]
    public async Task A_step_carries_its_message_table_stage_mode_rank_filtering_and_who_it_runs_as()
    {
        var set = await Fakes.Dataverse(Handler()).GetPluginRegistrationsAsync();
        var step = set.Steps.Single(s => s.Id == UpdateAccount);

        Assert.Equal(("Update", "account", null), (step.Message, step.PrimaryTable, step.SecondaryTable));
        Assert.Equal(("Post-operation", "Asynchronous", 1), (step.StageShown, step.ModeShown, step.Rank));
        Assert.True(step.IsAsync);
        Assert.True(step.IsEnabled);
        Assert.Equal(["accountnumber", "name"], step.FilteringColumns);
        Assert.Equal("accountnumber, name", step.FilteringShown);
        Assert.False(step.RunsOnEveryColumn);
        Assert.Equal((Integration, "Integration User"), (step.ImpersonatingUserId, step.RunsAsShown));
        Assert.Equal("Server Only", step.Deployment);
        Assert.Equal("Update of account · Post-operation · Asynchronous · rank 1", step.Summary);

        Assert.True(set.Steps.Single(s => s.Id == WebhookStep).IsServiceEndpointStep);
        Assert.Equal("Calling user", set.Steps.Single(s => s.Id == CreateAccount).RunsAsShown);
    }

    [Fact]
    public void An_update_step_with_no_filtering_columns_runs_on_every_column()
    {
        var step = new PluginStepRegistration(Guid.NewGuid(), "s", null, "Update", "account", null, 40, null, 0, null, 1, true,
            null, null, null, null, false, null, null, null, null, null, false, 1, null, null);

        Assert.True(step.RunsOnEveryColumn);
        Assert.Equal("All columns", step.FilteringShown);
        Assert.False((step with { Message = "Delete" }).RunsOnEveryColumn);
        Assert.Equal("—", (step with { Message = "Delete" }).FilteringShown);
    }

    [Fact]
    public async Task An_image_carries_its_type_alias_and_columns()
    {
        var set = await Fakes.Dataverse(Handler()).GetPluginRegistrationsAsync();
        var image = Assert.Single(set.Images);

        Assert.Equal((UpdateAccount, "pre", "PreImage", "Target"), (image.StepId, image.EntityAlias, image.ImageTypeShown, image.MessagePropertyName));
        Assert.Equal(["name", "ownerid"], image.Columns);
        Assert.False(image.HasAllColumns);
        Assert.Equal("All columns", (image with { Attributes = null }).ColumnsShown);
    }

    // ---------------------------------------------------------------- the tree

    [Fact]
    public async Task By_assembly_the_tree_is_assembly_type_step_image_then_endpoints_with_microsofts_hidden()
    {
        var tree = (await Index()).Build(new PluginTreeOptions());

        Assert.Equal(["Contoso.Plugins", "Orders webhook"], tree.Roots.Select(r => r.Title));
        var assembly = tree.Roots[0];
        Assert.Equal(PluginNodeKind.Assembly, assembly.Kind);
        Assert.Equal(3, assembly.StepCount);
        Assert.Equal(["Contoso.Plugins.AccountPlugin", "Contoso.Plugins.ContactPlugin"], assembly.Children.Select(t => t.Title));

        // Under a type, by message: Create before Update.
        var account = assembly.Children[0];
        Assert.Equal([CreateAccount, UpdateAccount], account.Children.Select(s => s.Id!.Value));
        var image = Assert.Single(account.Children[1].Children);
        Assert.Equal((PluginNodeKind.Image, PreImage), (image.Kind, image.Id!.Value));

        var webhook = tree.Roots[1];
        Assert.Equal((PluginNodeKind.Endpoint, "Webhook"), (webhook.Kind, webhook.Subtitle));
        Assert.Equal(WebhookStep, Assert.Single(webhook.Children).Id);

        Assert.DoesNotContain(tree.Steps, s => s.Id == SystemStep);
        Assert.Equal(4, tree.Steps.Count);
    }

    [Fact]
    public async Task Microsofts_own_assemblies_and_steps_show_when_asked_for()
    {
        var index = await Index();
        var tree = index.Build(new PluginTreeOptions(ShowMicrosoft: true));

        Assert.Contains(tree.Roots, r => r.Title == "Microsoft.Crm.ObjectModel");
        Assert.Contains(tree.Steps, s => s.Id == SystemStep);
        Assert.True(index.IsMicrosoft(SystemStep));
        Assert.True(index.IsMicrosoft(MicrosoftType));
        Assert.False(index.IsMicrosoft(PreImage));
    }

    [Fact]
    public async Task By_table_the_steps_on_each_message_run_in_stage_then_rank_order()
    {
        var tree = (await Index()).Build(new PluginTreeOptions(PluginTreeGrouping.Table));

        Assert.Equal(["account", "contact"], tree.Roots.Select(r => r.Title));
        var account = tree.Roots[0];
        Assert.Equal(3, account.StepCount);
        Assert.Equal(["Create", "Update"], account.Children.Select(m => m.Title));

        // Update of account: the plug-in (rank 1) before the webhook (rank 5), both post-operation.
        var update = account.Children[1];
        Assert.Equal([UpdateAccount, WebhookStep], update.Children.Select(s => s.Id!.Value));
        Assert.Contains("Contoso.Plugins.AccountPlugin", update.Children[0].Subtitle);
        Assert.Equal("table:account/message:Update", update.Key);
    }

    [Fact]
    public async Task By_message_tables_sit_under_each_message()
    {
        var tree = (await Index()).Build(new PluginTreeOptions(PluginTreeGrouping.Message));

        Assert.Equal(["Create", "Update"], tree.Roots.Select(r => r.Title));
        Assert.Equal(["account", "contact"], tree.Roots[1].Children.Select(t => t.Title));
    }

    [Fact]
    public async Task The_state_filter_narrows_steps_and_drops_types_left_with_none()
    {
        var index = await Index();

        var disabled = index.Build(new PluginTreeOptions(State: PluginStepStateFilter.Disabled));
        Assert.Equal(UpdateContact, Assert.Single(disabled.Steps).Id);
        var assembly = Assert.Single(disabled.Roots);
        Assert.Equal("Contoso.Plugins.ContactPlugin", Assert.Single(assembly.Children).Title);

        var enabled = index.Build(new PluginTreeOptions(State: PluginStepStateFilter.Enabled));
        Assert.DoesNotContain(enabled.Steps, s => s.Id == UpdateContact);
    }

    [Fact]
    public async Task A_search_finds_steps_by_filtering_column_or_image_and_a_type_by_its_name()
    {
        var index = await Index();

        // A filtering column: only the step filtered on it.
        var byColumn = index.Build(new PluginTreeOptions(Search: "accountnumber"));
        Assert.Equal(UpdateAccount, Assert.Single(byColumn.Steps).Id);

        // An image column.
        Assert.Equal(UpdateAccount, Assert.Single(index.Build(new PluginTreeOptions(Search: "ownerid")).Steps).Id);

        // A type's own name keeps all its steps.
        var byType = index.Build(new PluginTreeOptions(Search: "ContactPlugin"));
        Assert.Equal(UpdateContact, Assert.Single(byType.Steps).Id);

        // Words must all match: message and table together.
        var byTable = index.Build(new PluginTreeOptions(PluginTreeGrouping.Table, Search: "create account"));
        Assert.Equal(CreateAccount, Assert.Single(byTable.Steps).Id);

        Assert.Empty(index.Build(new PluginTreeOptions(Search: "nothing-like-this")).Roots);
    }

    [Fact]
    public async Task Nodes_are_found_by_registration_id_and_key()
    {
        var tree = (await Index()).Build(new PluginTreeOptions());

        Assert.Equal(PluginNodeKind.Step, tree.Find(UpdateAccount)!.Kind);
        Assert.Equal(UpdateAccount, tree.Find(PreImage)!.Parent!.Id);
        Assert.Same(tree.Find(ContosoAssembly), tree.Find($"assembly:{ContosoAssembly}"));
        Assert.Null(tree.Find(SystemStep));
    }

    [Fact]
    public async Task A_step_whose_handler_was_not_read_is_listed_under_its_handlers_name()
    {
        var set = await Fakes.Dataverse(Handler()).GetPluginRegistrationsAsync();
        var orphan = set.Steps.Single(s => s.Id == UpdateAccount) with { Id = Guid.NewGuid(), HandlerId = Guid.NewGuid(), Handler = "Gone.Plugin" };
        var index = new PluginRegistrationIndex(set with { Steps = [.. set.Steps, orphan], Images = [] });

        var tree = index.Build(new PluginTreeOptions());

        var node = tree.Roots.Single(r => r.Kind == PluginNodeKind.Handler);
        Assert.Equal("Gone.Plugin", node.Title);
        Assert.Equal(orphan.Id, Assert.Single(node.Children).Id);
    }

    [Fact]
    public async Task A_warning_marks_an_update_step_on_every_column()
    {
        var set = await Fakes.Dataverse(Handler()).GetPluginRegistrationsAsync();
        var tree = new PluginRegistrationIndex(set).Build(new PluginTreeOptions());

        Assert.True(tree.Find(UpdateContact)!.IsWarning);   // Update with no filtering columns
        Assert.False(tree.Find(UpdateAccount)!.IsWarning);  // filtered to two
        Assert.False(tree.Find(CreateAccount)!.IsWarning);  // Create does not filter on columns
        Assert.True(tree.Find(UpdateContact)!.IsDisabled);
        Assert.True(tree.Find(UpdateAccount)!.IsAsync);
    }

    [Theory]
    [InlineData(PluginNodeKind.Type, "Plug-in type")]
    [InlineData(PluginNodeKind.Endpoint, "Service endpoint")]
    [InlineData(PluginNodeKind.Image, "Step image")]
    [InlineData(PluginNodeKind.Step, "Step")]
    public void A_nodes_kind_is_headed_in_words(PluginNodeKind kind, string label) =>
        Assert.Equal(label, new PluginTreeNode("k", kind, "title", null, null, null).KindLabel);
}

internal static class PluginRegistrationServing
{
    /// <summary>Rows for one table: all of them, or with a $filter only those whose <paramref name="lookup"/> it names.</summary>
    public static FakeHttpHandler Serve(this FakeHttpHandler handler, string urlContains, string lookup, Task? hold,
        params Dictionary<string, object?>[] rows) =>
        handler.OnAsync(HttpMethod.Get, urlContains, async request =>
        {
            if (hold is not null) await hold;
            var url = request.Url;
            var served = url.Contains("$filter=", StringComparison.Ordinal)
                ? rows.Where(row => row.TryGetValue(lookup, out var id) && id is not null &&
                                    url.Contains(id.ToString()!, StringComparison.OrdinalIgnoreCase))
                : rows;
            return FakeHttpHandler.Json(JsonSerializer.Serialize(new { value = served }));
        });
}
