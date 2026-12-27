using System.Net.Http;
using System.Text.Json;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Models;
using PPObjectSearch.Services;
using PPObjectSearch.Tests.Infrastructure;

namespace PPObjectSearch.Tests.Dataverse;

/// <summary>A model-driven app's Overview: its record, sitemap and why each item shows, components, checks, commands and settings.</summary>
public class ModelDrivenAppOverviewTests
{
    private static readonly Guid Id = Guid.Parse("34343434-3434-3434-3434-343434343434");
    private static readonly Guid Unique = Guid.Parse("56565656-5656-5656-5656-565656565656");
    private static readonly Guid AccountTable = Guid.Parse("a1a1a1a1-0000-0000-0000-000000000001");
    private static readonly Guid CaseTable = Guid.Parse("a1a1a1a1-0000-0000-0000-000000000002");
    private static readonly Guid ContactTable = Guid.Parse("a1a1a1a1-0000-0000-0000-000000000003");
    private static readonly Guid AccountForm = Guid.Parse("f0f0f0f0-0000-0000-0000-000000000001");
    private static readonly Guid CaseView = Guid.Parse("e0e0e0e0-0000-0000-0000-000000000001");
    private static readonly Guid Dashboard = Guid.Parse("d0d0d0d0-0000-0000-0000-000000000001");
    private static readonly Guid Icon = Guid.Parse("b0b0b0b0-0000-0000-0000-000000000001");
    private static readonly Guid SalesManager = Guid.Parse("c1c1c1c1-0000-0000-0000-000000000001");
    private static readonly Guid BasicUser = Guid.Parse("c1c1c1c1-0000-0000-0000-000000000002");
    private static readonly Guid Setting = Guid.Parse("5e5e5e5e-0000-0000-0000-000000000001");

    private const string Formatted = "@OData.Community.Display.V1.FormattedValue";

    private static SolutionComponentItem Item() => new() { Name = "x", ComponentTypeName = "T", ComponentType = 80, ObjectId = Id };

    private static string? Value(ComponentOverview overview, string label) => overview.Properties.Single(p => p.Label == label).Value;

    private static string Privileges(params string[] names) => JsonSerializer.Serialize(new
    {
        RolePrivileges = names.Select((n, i) => new { PrivilegeId = $"00000000-0000-0000-0000-{i + 1:D12}", PrivilegeName = n, Depth = "Global" })
    });

    private static FakeHttpHandler SalesHub(string? sitemap = null, int state = 0)
    {
        sitemap ??= $$"""
            <SiteMap>
              <Area Id="area1">
                <Group Id="g" Title="Customers">
                  <SubArea Id="NewSubArea_1" Entity="account" />
                  <SubArea Id="cases" Entity="incident" Title="Cases"><Privilege Entity="incident" Privilege="Write" /></SubArea>
                  <SubArea Id="contacts" Entity="contact" Title="Contacts" Client="Web" />
                  <SubArea Id="home" DashboardId="{{{Dashboard}}}" />
                </Group>
              </Area>
            </SiteMap>
            """;

        return new FakeHttpHandler()
            .OnJson(HttpMethod.Get, $"appmodules({Id})/appmoduleroles_association", $$"""
                {"value":[{"roleid":"{{SalesManager}}","name":"Sales Manager"},{"roleid":"{{BasicUser}}","name":"Basic User"}]}
                """)
            .OnJson(HttpMethod.Get, $"appmodules({Id})?", JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["name"] = "Sales Hub", ["uniquename"] = "new_sales", ["description"] = "For sellers", ["appmoduleversion"] = "1.0.0.0",
                ["navigationtype" + Formatted] = "Single session", ["statecode"] = state, ["statecode" + Formatted] = state == 0 ? "Active" : "Inactive",
                ["isdefault"] = false, ["isfeatured"] = true, ["webresourceid"] = Icon.ToString(), ["appmoduleidunique"] = Unique.ToString(),
                ["eventhandlers"] = """<events><event name="onload"><Handler functionName="Sales.onLoad" libraryName="new_/sales.js" /></event></events>"""
            }))
            .OnJson(HttpMethod.Get, "webresourceset?", $$"""{"value":[{"webresourceid":"{{Icon}}","name":"new_/icon.svg","displayname":"Sales icon"}]}""")
            .OnJson(HttpMethod.Get, "EntityDefinitions?$select=MetadataId", $$$$"""
                {"value":[
                  {"MetadataId":"{{{{AccountTable}}}}","LogicalName":"account","DisplayName":{"UserLocalizedLabel":{"Label":"Account"}},"DisplayCollectionName":{"UserLocalizedLabel":{"Label":"Accounts"}}},
                  {"MetadataId":"{{{{CaseTable}}}}","LogicalName":"incident","DisplayName":{"UserLocalizedLabel":{"Label":"Case"}},"DisplayCollectionName":{"UserLocalizedLabel":{"Label":"Cases"}}},
                  {"MetadataId":"{{{{ContactTable}}}}","LogicalName":"contact","DisplayName":{"UserLocalizedLabel":{"Label":"Contact"}},"DisplayCollectionName":{"UserLocalizedLabel":{"Label":"Contacts"}}}
                ]}
                """)
            .OnJson(HttpMethod.Get, "appmodulecomponents?", $$"""
                {"value":[
                  {"componenttype":1,"objectid":"{{AccountTable}}"},
                  {"componenttype":1,"objectid":"{{CaseTable}}"},
                  {"componenttype":60,"objectid":"{{AccountForm}}"},
                  {"componenttype":26,"objectid":"{{CaseView}}"}
                ]}
                """)
            .OnJson(HttpMethod.Get, "systemforms?$select=formid,name,objecttypecode", $$"""
                {"value":[{"formid":"{{AccountForm}}","name":"Account main","objecttypecode":"account","type":2}]}
                """)
            .OnJson(HttpMethod.Get, "systemforms?$select=formid,name&", $$"""{"value":[{"formid":"{{Dashboard}}","name":"Sales overview"}]}""")
            .OnJson(HttpMethod.Get, "savedqueries?", $$"""{"value":[{"savedqueryid":"{{CaseView}}","name":"Active cases","returnedtypecode":"incident"}]}""")
            .OnJson(HttpMethod.Get, "sitemaps?", JsonSerializer.Serialize(new { value = new[] { new { sitemapxml = sitemap } } }))
            .OnJson(HttpMethod.Get, "EntityDefinitions(LogicalName='account')", """
                {"Privileges":[{"PrivilegeId":"00000000-0000-0000-0000-0000000000a1","PrivilegeType":"Read","Name":"prvReadAccount"}]}
                """)
            .OnJson(HttpMethod.Get, "EntityDefinitions(LogicalName='incident')", """
                {"Privileges":[{"PrivilegeId":"00000000-0000-0000-0000-0000000000b1","PrivilegeType":"Read","Name":"prvReadIncident"},
                               {"PrivilegeId":"00000000-0000-0000-0000-0000000000b2","PrivilegeType":"Write","Name":"prvWriteIncident"}]}
                """)
            .OnJson(HttpMethod.Get, $"RetrieveRolePrivilegesRole(RoleId={SalesManager})", Privileges("prvReadAccount", "prvReadIncident", "prvWriteIncident", "prvReadContact"))
            .OnJson(HttpMethod.Get, $"RetrieveRolePrivilegesRole(RoleId={BasicUser})", Privileges("prvReadAccount", "prvReadIncident"))
            .OnJson(HttpMethod.Get, "ValidateApp(", """
                {"AppValidationResponse":{"ValidationSuccess":false,"ValidationIssueList":[
                  {"ErrorType":"Warning","Message":"The table has no chart","DisplayName":"Case"}]}}
                """)
            .OnJson(HttpMethod.Get, "appactions?", $$"""
                {"value":[{"buttonlabeltext":"Escalate","location":0,"location{{Formatted}}":"Form","context":1,"contextvalue":"incident",
                           "visibilitytype":1,"visibilityformulafunctionname":"CanEscalate","onclickeventtype":2,
                           "onclickeventjavascriptfunctionname":"Sales.escalate","_onclickeventjavascriptwebresourceid_value{{Formatted}}":"new_/sales.js",
                           "hidden":false,"sequence":10}]}
                """)
            .OnJson(HttpMethod.Get, "appsettings?", $$"""
                {"value":[{"_settingdefinitionid_value":"{{Setting}}","_settingdefinitionid_value{{Formatted}}":"SessionTimeout","value":"30"}]}
                """)
            .OnJson(HttpMethod.Get, "settingdefinitions?", $$"""
                {"value":[{"settingdefinitionid":"{{Setting}}","uniquename":"SessionTimeout","displayname":"Session timeout","defaultvalue":"60"}]}
                """);
    }

    [Fact]
    public async Task A_model_driven_app_shows_its_record_and_every_part_in_order()
    {
        var handler = SalesHub();

        var overview = await Fakes.Dataverse(handler).GetOverviewAsync(Item());

        Assert.Empty(overview.Problems);
        Assert.Equal("Sales Hub", Value(overview, "Name"));
        Assert.Equal("Active", Value(overview, "Status"));
        Assert.Equal("No", Value(overview, "Default app"));
        Assert.Equal("Yes", Value(overview, "Featured"));
        Assert.Equal("Sales icon (new_/icon.svg)", Value(overview, "Icon"));
        Assert.Equal(
            ["Checks", "Navigation (sitemap)", "Tables in the app", "Dashboards, processes and other parts", "Security roles with access",
             "Commands", "App settings", "Scripts that run with the app"],
            overview.Tables.Select(t => t.Title));
        Assert.Contains(handler.Requests, r => r.Url.Contains($"_appmoduleidunique_value eq {Unique}"));
        Assert.Contains(handler.Requests, r => r.Url.Contains("sitemapnameunique eq 'new_sales'"));
        Assert.Contains(handler.Requests, r => r.Url.Contains($"_appmoduleid_value eq {Id}"));
    }

    [Fact]
    public async Task The_sitemap_titles_items_as_the_app_does_and_says_who_each_is_hidden_from()
    {
        var overview = await Fakes.Dataverse(SalesHub()).GetOverviewAsync(Item());

        var tree = overview.Tables.Single(t => t.Title == "Navigation (sitemap)");
        var lines = tree.Tree!;
        Assert.Equal(["area1", "Customers", "Accounts", "Cases", "Contacts", "Sales overview"], lines.Select(l => l.Text));
        Assert.Equal(["Table: Account (account)", "Table: Case (incident)", "Table: Contact (contact)", "Dashboard: Sales overview"],
            lines.Skip(2).Select(l => l.Opens));
        Assert.Equal(["Basic User", "Sales Manager"], tree.AppRoles!);

        Assert.Equal([new OverviewNote(OverviewNoteKind.Classic, "No title - shown here by its id")], lines[0].Notes);
        Assert.Empty(lines[2].Notes);
        Assert.Equal(["prvReadAccount"], lines[2].Needs.Select(n => n.PrivilegeName));
        Assert.Equal(
        [
            new OverviewNote(OverviewNoteKind.Rule, "Needs Write on incident - set on this item"),
            new OverviewNote(OverviewNoteKind.Hidden, "Hidden from Basic User - no Write on incident")
        ], lines[3].Notes);

        // contact's privileges were not read, so its Read is taken to be prvReadcontact.
        Assert.Equal(
        [
            new OverviewNote(OverviewNoteKind.Problem, "contact is not one of the app's tables"),
            new OverviewNote(OverviewNoteKind.Hidden, "Hidden from Basic User - no Read on contact"),
            new OverviewNote(OverviewNoteKind.Classic, "Classic settings: Client=Web")
        ], lines[4].Notes);
        Assert.Empty(lines[5].Needs);
    }

    [Fact]
    public async Task Tables_list_their_chosen_forms_views_and_charts_or_all_when_none_is_chosen()
    {
        var overview = await Fakes.Dataverse(SalesHub()).GetOverviewAsync(Item());

        Assert.Equal(
        [
            ["Account", "account", "Account main", "All views (none chosen)", "All charts (none chosen)", "Yes"],
            ["Case", "incident", "All forms (none chosen)", "Active cases", "All charts (none chosen)", "Yes"]
        ], overview.Tables.Single(t => t.Title == "Tables in the app").Rows);
        Assert.Equal(
        [
            ["Dashboard", "All dashboards (none chosen)", null],
            ["Business process flow", "All business process flows (none chosen)", null]
        ], overview.Tables.Single(t => t.Title == "Dashboards, processes and other parts").Rows);
    }

    [Fact]
    public async Task Roles_checks_commands_settings_and_scripts_are_listed()
    {
        var overview = await Fakes.Dataverse(SalesHub()).GetOverviewAsync(Item());

        Assert.Equal([["Basic User", "2 of 4"], ["Sales Manager", "4 of 4"]], overview.Tables.Single(t => t.Title == "Security roles with access").Rows);
        Assert.Equal(
        [
            ["Warning", "Navigation item: contact is not one of the app's tables", "Navigation: Contacts"],
            ["Warning", "The table has no chart", "Case"]
        ], overview.Tables.Single(t => t.Title == "Checks").Rows);
        Assert.Equal(
            [["Escalate", "Form", "incident", "When CanEscalate is true", "JavaScript: Sales.escalate in new_/sales.js"]],
            overview.Tables.Single(t => t.Title == "Commands").Rows);
        Assert.Equal([["Session timeout", "30", "60"]], overview.Tables.Single(t => t.Title == "App settings").Rows);
        Assert.Equal([["onload", "new_/sales.js", "Sales.onLoad"]], overview.Tables.Single(t => t.Title == "Scripts that run with the app").Rows);
    }

    [Fact]
    public async Task An_item_no_role_shows_and_an_app_turned_off_are_checks()
    {
        var sitemap = """<SiteMap><Area Id="a" Title="A"><Group Id="g" Title="G"><SubArea Id="s" Entity="incident" Title="Escalations"><Privilege Privilege="ExportToExcel" /></SubArea></Group></Area></SiteMap>""";

        var overview = await Fakes.Dataverse(SalesHub(sitemap, state: 1)).GetOverviewAsync(Item());

        var checks = overview.Tables.Single(t => t.Title == "Checks").Rows;
        Assert.Contains(["Warning", "The app is turned off (Inactive), so no one can open it", "App"], checks);
        Assert.Contains(["Warning", "Navigation item: No role the app is shared with shows it on its own - they lack ExportToExcel", "Navigation: Escalations"], checks);
    }

    [Fact]
    public async Task An_app_without_a_unique_name_lists_its_parts_without_a_sitemap()
    {
        var handler = new FakeHttpHandler()
            .OnJson(HttpMethod.Get, $"appmodules({Id})/appmoduleroles_association", """{"value":[]}""")
            .OnJson(HttpMethod.Get, $"appmodules({Id})?", """{"name":"Nameless"}""")
            .OnJson(HttpMethod.Get, "EntityDefinitions?", """{"value":[]}""")
            .OnJson(HttpMethod.Get, "appmodulecomponents?", """{"value":[]}""")
            .OnJson(HttpMethod.Get, "ValidateApp(", """{"AppValidationResponse":{"ValidationSuccess":true,"ValidationIssueList":[]}}""")
            .OnJson(HttpMethod.Get, "appactions?", """{"value":[]}""")
            .OnJson(HttpMethod.Get, "appsettings?", """{"value":[]}""");

        var overview = await Fakes.Dataverse(handler).GetOverviewAsync(Item());

        Assert.Empty(overview.Problems);
        Assert.DoesNotContain(handler.Requests, r => r.Url.Contains("sitemaps"));
        Assert.DoesNotContain(overview.Tables, t => t.Title.StartsWith("Navigation", StringComparison.Ordinal));
        Assert.Empty(overview.Tables.Single(t => t.Title == "Checks").Rows);
        Assert.Contains(handler.Requests, r => r.Url.Contains($"_appmoduleidunique_value eq {Id}"));
    }

    [Fact]
    public async Task Each_failing_part_of_a_model_driven_app_is_reported_on_its_own()
    {
        var overview = await Fakes.Dataverse(new FakeHttpHandler()).GetOverviewAsync(Item());

        Assert.Equal(
            ["app", "table names", "components", "security roles", "app checker", "commands", "app settings"],
            overview.Problems.Select(p => p[..p.IndexOf(':')]));
        Assert.DoesNotContain(overview.Tables, t => t.Title == "Checks");
    }

    [Theory]
    [InlineData("""{"onload":[{"libraryName":"new_/a.js","functionName":"A.load"}]}""", "onload|new_/a.js|A.load")]
    [InlineData("""<events><event name="onload"><Handler functionName="A.load" libraryName="new_/a.js" /></event></events>""", "onload|new_/a.js|A.load")]
    [InlineData("", "")]
    public void App_event_handlers_read_from_json_or_xml(string raw, string expected)
    {
        var rows = DataverseClient.AppEventHandlers(raw)!;

        Assert.Equal(expected, string.Join(";", rows.Select(r => string.Join("|", r))));
        Assert.Null(DataverseClient.AppEventHandlers("plain text"));
    }

    [Fact]
    public void Checker_issues_read_their_severity_by_name_or_number()
    {
        using var doc = JsonDocument.Parse("""
            {"AppValidationResponse":{"ValidationIssueList":[
              {"ErrorType":1,"Message":"No form","DisplayName":"Main","ParentEntityName":"Case"},
              {"ErrorType":"Warning","Message":"No chart"}]}}
            """);

        Assert.Equal([["Error", "No form", "Main (Case)"], ["Warning", "No chart", null]], DataverseClient.CheckerIssues(doc.RootElement));
    }

    [Fact]
    public void A_checker_issue_without_a_message_lists_the_components_it_needs_or_gives_its_code()
    {
        using var doc = JsonDocument.Parse("""
            {"AppValidationResponse":{"ValidationIssueList":[
              {"ErrorType":"Warning","Message":"","DisplayName":"Site Map","RequiredComponents":[
                {"ComponentType":1,"DisplayName":"Offence","SchemaName":"ect_offence"},
                {"ComponentType":1,"DisplayName":"Offence","SchemaName":"ect_offence"},
                {"ComponentType":26,"SchemaName":"ect_activecases","ParentEntityName":"incident"}]},
              {"ErrorType":"Warning","DisplayName":"Workspace 1","RequiredComponents":[{"ComponentType":60,"DisplayName":"Case main"}]},
              {"ErrorType":"Warning","DisplayName":"Appointment","CRMErrorCode":-2147155966},
              {"ErrorType":"Warning","DisplayName":"Role main form"}]}}
            """);

        Assert.Equal(
        [
            ["Warning", "Needs 2 components the app does not include: Table Offence, View ect_activecases (incident)", "Site Map"],
            ["Warning", "Needs a component the app does not include: Form Case main", "Workspace 1"],
            ["Warning", "The app checker gave no message (error code 0x80050002)", "Appointment"],
            ["Warning", "The app checker gave no message", "Role main form"]
        ], DataverseClient.CheckerIssues(doc.RootElement));
    }

    [Fact]
    public void A_long_list_of_needed_components_is_cut_short()
    {
        var required = string.Join(",", Enumerable.Range(1, 11).Select(i => $$"""{"ComponentType":1,"DisplayName":"T{{i}}"}"""));
        using var doc = JsonDocument.Parse($$"""{"RequiredComponents":[{{required}}]}""");

        Assert.Equal("Needs 11 components the app does not include: Table T1, Table T2, Table T3, Table T4, Table T5, Table T6, Table T7, Table T8 and 3 more",
            DataverseClient.RequiredMessage(doc.RootElement));
    }

    [Fact]
    public void Without_a_table_s_metadata_its_privilege_is_guessed_and_an_org_owned_table_has_no_assign()
    {
        var entries = SitemapReader.Read("""
            <SiteMap><Area Id="a"><Group Id="g">
              <SubArea Id="x" Entity="new_thing"><Privilege Entity="new_setting" Privilege="Assign" /></SubArea>
            </Group></Area></SiteMap>
            """);
        var context = new SitemapContext
        {
            TablePrivileges = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase)
            {
                ["new_setting"] = new Dictionary<string, string> { ["Read"] = "prvReadnew_setting" }
            }
        };

        var item = DataverseClient.SitemapLines(entries, context).Single(l => l.Depth == 2);

        Assert.Equal("new_thing", item.Text);
        Assert.Equal(["prvReadnew_thing"], item.Needs.Select(n => n.PrivilegeName));
    }

    [Fact]
    public async Task A_users_privileges_come_from_their_own_roles_and_their_teams()
    {
        var user = Guid.Parse("99999999-0000-0000-0000-000000000001");
        var team = Guid.Parse("99999999-0000-0000-0000-000000000002");
        var handler = new FakeHttpHandler()
            .OnJson(HttpMethod.Get, $"systemusers({user})/systemuserroles_association", $$"""{"value":[{"roleid":"{{SalesManager}}","name":"Sales Manager"}]}""")
            .OnJson(HttpMethod.Get, $"systemusers({user})/teammembership_association", $$"""{"value":[{"teamid":"{{team}}","name":"Service"}]}""")
            .OnJson(HttpMethod.Get, $"teams({team})/teamroles_association", $$"""{"value":[{"roleid":"{{BasicUser}}","name":"Basic User"}]}""")
            .OnJson(HttpMethod.Get, $"RetrieveRolePrivilegesRole(RoleId={SalesManager})", Privileges("prvReadAccount"))
            .OnJson(HttpMethod.Get, $"RetrieveRolePrivilegesRole(RoleId={BasicUser})", """
                {"RolePrivileges":[{"PrivilegeId":"00000000-0000-0000-0000-000000000009","PrivilegeName":"prvReadContact","Depth":"Basic"}]}
                """);

        var privileges = await Fakes.Dataverse(handler).GetUserPrivilegesAsync(user);

        Assert.True(privileges.Privileges.SetEquals(["prvReadAccount", "prvReadContact"]));
        Assert.Equal(["Sales Manager", "Basic User"], privileges.Roles);
    }

    [Fact]
    public void Each_checker_issue_keeps_every_component_it_needs_for_the_checks_part()
    {
        var required = string.Join(",", Enumerable.Range(1, 11).Select(i => $$"""{"ComponentType":1,"DisplayName":"T{{i}}"}"""));
        using var doc = JsonDocument.Parse($$$"""
            {"AppValidationResponse":{"ValidationIssueList":[
              {"ErrorType":"Error","DisplayName":"Site Map","RequiredComponents":[{{{required}}}]},
              {"ErrorType":"Warning","Message":"No chart","DisplayName":"Case"}]}}
            """);

        var needed = DataverseClient.CheckerNeeded(doc.RootElement);

        Assert.Equal(11, needed[0].Count);
        Assert.Equal("Table T11", needed[0][10]);
        Assert.Empty(needed[1]);
    }

    [Fact]
    public async Task The_checks_part_counts_each_severity_and_folds_the_needed_components()
    {
        var overview = await Fakes.Dataverse(SalesHub()).GetOverviewAsync(Item());
        var table = overview.Tables.Single(t => t.Title == "Checks");

        var part = Assert.IsType<PPObjectSearch.ViewModels.OverviewChecksPart>(PPObjectSearch.ViewModels.OverviewPart.From(table));

        Assert.Equal(0, part.ErrorCount);
        Assert.Equal("2 warnings", part.WarningsText);
        Assert.False(part.IsClean);
        Assert.Equal("Navigation: Contacts", part.Checks[0].Where);
        Assert.False(part.Checks[0].HasNeeded);
    }

    [Fact]
    public void An_issue_that_needs_components_says_how_many_and_lists_them_all()
    {
        var check = new PPObjectSearch.ViewModels.OverviewCheck(["Error", "Needs 12 components the app does not include: …", "Form Case quick create"],
            Enumerable.Range(1, 12).Select(i => $"Table T{i}").ToList());

        Assert.True(check.IsError);
        Assert.Equal("Needs 12 components the app does not include.", check.Issue);
        Assert.Equal("12 needed components", check.NeededHeading);
        Assert.Equal(12, check.Needed.Count);
    }

    [Fact]
    public async Task A_clean_app_says_no_problems_were_found()
    {
        var handler = new FakeHttpHandler()
            .OnJson(HttpMethod.Get, $"appmodules({Id})/appmoduleroles_association", """{"value":[]}""")
            .OnJson(HttpMethod.Get, $"appmodules({Id})?", """{"name":"Nameless"}""")
            .OnJson(HttpMethod.Get, "EntityDefinitions?", """{"value":[]}""")
            .OnJson(HttpMethod.Get, "appmodulecomponents?", """{"value":[]}""")
            .OnJson(HttpMethod.Get, "ValidateApp(", """{"AppValidationResponse":{"ValidationSuccess":true,"ValidationIssueList":[]}}""")
            .OnJson(HttpMethod.Get, "appactions?", """{"value":[]}""")
            .OnJson(HttpMethod.Get, "appsettings?", """{"value":[]}""");

        var overview = await Fakes.Dataverse(handler).GetOverviewAsync(Item());
        var part = Assert.IsType<PPObjectSearch.ViewModels.OverviewChecksPart>(
            PPObjectSearch.ViewModels.OverviewPart.From(overview.Tables.Single(t => t.Title == "Checks")));

        Assert.True(part.IsClean);
    }
}
