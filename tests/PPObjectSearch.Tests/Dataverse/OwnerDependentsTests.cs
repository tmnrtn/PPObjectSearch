using System.Net;
using System.Net.Http;
using System.Text.Json;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Models;
using PPObjectSearch.Services;
using PPObjectSearch.Tests.Infrastructure;

namespace PPObjectSearch.Tests.Dataverse;

/// <summary>
/// What depends on a user or a team besides the rows they own: their flows, connections and the
/// connection references and flows that use those, the plug-in steps that run as them.
/// </summary>
public class OwnerDependentsTests
{
    private const string Fv = "@OData.Community.Display.V1.FormattedValue";
    private const string AdminConnections = "Microsoft.PowerApps/scopes/admin/environments/env-1/connections";

    private static readonly Guid Alice = Guid.Parse("11111111-0000-0000-0000-000000000001");
    private static readonly Guid AliceEntra = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");

    private static readonly Guid OwnedFlow = Guid.Parse("33333333-0000-0000-0000-000000000001");
    private static readonly Guid OwnedWorkflow = Guid.Parse("33333333-0000-0000-0000-000000000002");
    private static readonly Guid BobsFlow = Guid.Parse("33333333-0000-0000-0000-000000000003");
    private static readonly Guid EmbeddedFlow = Guid.Parse("33333333-0000-0000-0000-000000000004");
    private static readonly Guid UnrelatedFlow = Guid.Parse("33333333-0000-0000-0000-000000000005");

    private static readonly Guid OwnedReference = Guid.Parse("44444444-0000-0000-0000-000000000001");
    private static readonly Guid BoundReference = Guid.Parse("44444444-0000-0000-0000-000000000002");
    private static readonly Guid Step = Guid.Parse("55555555-0000-0000-0000-000000000001");
    private static readonly Guid App = Guid.Parse("66666666-0000-0000-0000-000000000001");
    private static readonly Guid Team = Guid.Parse("77777777-0000-0000-0000-000000000001");

    private static object Process(Guid id, string name, int category, int state, string owner) => new Dictionary<string, object?>
    {
        ["workflowid"] = id.ToString(), ["name"] = name, ["category"] = category, ["statecode"] = state,
        ["workflowidunique"] = Guid.NewGuid().ToString(), ["_ownerid_value"] = Guid.NewGuid().ToString(), ["_ownerid_value" + Fv] = owner
    };

    private static object Reference(Guid id, string logicalName, string display, string? connection) => new Dictionary<string, object?>
    {
        ["connectionreferenceid"] = id.ToString(), ["connectionreferencelogicalname"] = logicalName,
        ["connectionreferencedisplayname"] = display, ["connectorid"] = "/providers/Microsoft.PowerApps/apis/shared_office365",
        ["connectionid"] = connection
    };

    private static object Connection(string name, string display, string? objectId, string status, string? upn = null) => new
    {
        name,
        properties = new
        {
            displayName = display, apiId = "/providers/Microsoft.PowerApps/apis/shared_office365",
            statuses = new[] { new { status } },
            createdBy = new { id = objectId, userPrincipalName = upn }
        }
    };

    private static string Rows(params object[] rows) => JsonSerializer.Serialize(new { value = rows });

    /// <summary>A flow definition with one connection, given as its JSON.</summary>
    private static string Definition(string connection) =>
        "{\"properties\":{\"connectionReferences\":{\"shared_office365\":{\"connection\":" + connection + "}}}}";

    /// <summary>
    /// Alice owns a flow and a classic workflow, a connection reference and an app; a plug-in step
    /// runs as her; she administers a team. She made one of the environment's two connections: a
    /// reference Bob owns is bound to it, Bob's flow uses it through that reference, and another
    /// flow embeds it.
    /// </summary>
    private static FakeHttpHandler Handler() => new FakeHttpHandler()
        .OnJson(HttpMethod.Get, $"_ownerid_value eq {Alice} and type eq 1", Rows(
            Process(OwnedFlow, "Nightly sync", 5, 1, "Alice Smith"),
            Process(OwnedWorkflow, "Assign case", 0, 0, "Alice Smith")))
        .OnJson(HttpMethod.Get, "category eq 5 and type eq 1", Rows(
            Process(OwnedFlow, "Nightly sync", 5, 1, "Alice Smith"),
            Process(BobsFlow, "Invoice mailer", 5, 1, "Bob Jones"),
            Process(EmbeddedFlow, "My approvals", 5, 0, "Carol White"),
            Process(UnrelatedFlow, "Other", 5, 1, "Bob Jones")))
        .OnJson(HttpMethod.Get, "workflowid,clientdata", Rows(
            new { workflowid = OwnedFlow.ToString(), clientdata = Definition("{}") },
            new { workflowid = BobsFlow.ToString(), clientdata = Definition("""{"connectionReferenceLogicalName":"new_bobsoutlook"}""") },
            new { workflowid = EmbeddedFlow.ToString(), clientdata = Definition("""{"name":"shared-office365-alice"}""") },
            new { workflowid = UnrelatedFlow.ToString(), clientdata = Definition("""{"name":"shared-office365-bob"}""") }))
        .OnJson(HttpMethod.Get, $"connectionreferences?$select=connectionreferenceid,connectionreferencelogicalname,connectionreferencedisplayname,connectorid,connectionid&$filter=_ownerid_value eq {Alice}",
            Rows(Reference(OwnedReference, "new_aliceoutlook", "Alice's Outlook", null)))
        .OnJson(HttpMethod.Get, "connectionid eq 'shared-office365-alice'",
            Rows(Reference(BoundReference, "new_bobsoutlook", "Bob's Outlook", "shared-office365-alice")))
        .OnJson(HttpMethod.Get, "canvasapps?", Rows(new { canvasappid = App.ToString(), displayname = "Leave requests" }))
        .OnJson(HttpMethod.Get, "sdkmessageprocessingsteps?", Rows(new { sdkmessageprocessingstepid = Step.ToString(), name = "Audit on update", statecode = 1 }))
        .OnJson(HttpMethod.Get, "teams?", Rows(new { teamid = Team.ToString(), name = "Service Desk" }))
        .OnJson(HttpMethod.Get, $"systemusers({Alice})", JsonSerializer.Serialize(new
        {
            azureactivedirectoryobjectid = AliceEntra.ToString(), domainname = "alice@contoso.com", internalemailaddress = "alice@contoso.com"
        }))
        .OnJson(HttpMethod.Get, AdminConnections, Rows(
            Connection("shared-office365-alice", "alice@contoso.com", AliceEntra.ToString(), "Error"),
            Connection("shared-office365-bob", "bob@contoso.com", Guid.NewGuid().ToString(), "Connected")));

    private static Task<OwnerDependentsResult> Find(FakeHttpHandler handler, bool isTeam = false, string? environmentId = "env-1") =>
        OwnerDependents.FindAsync(Fakes.Dataverse(handler), Alice, isTeam, environmentId);

    [Fact]
    public async Task A_users_connections_and_everything_that_reaches_them_are_listed_most_urgent_first()
    {
        var result = await Find(Handler());

        Assert.Equal(
        [
            ("Connection", "'alice@contoso.com' (shared_office365)"),
            ("Cloud flow", "Invoice mailer"),
            ("Cloud flow", "My approvals"),
            ("Cloud flow", "Nightly sync"),
            ("Connection reference", "Alice's Outlook"),
            ("Connection reference", "Bob's Outlook"),
            ("Plug-in step", "Audit on update"),
            ("Classic workflow", "Assign case"),
            ("Canvas app", "Leave requests"),
            ("Team", "Service Desk")
        ], result.Items.Select(i => (i.Kind, i.Name)));
        Assert.Null(result.ConnectionsNote);
        Assert.Equal(10, result.Found);
    }

    [Fact]
    public async Task Each_says_how_it_depends_on_them_and_whether_it_is_already_failing()
    {
        var items = (await Find(Handler())).Items.ToDictionary(i => i.Name);

        Assert.Equal("Error", items["'alice@contoso.com' (shared_office365)"].State);
        Assert.True(items["'alice@contoso.com' (shared_office365)"].IsStateBad);
        Assert.Null(items["'alice@contoso.com' (shared_office365)"].Item);

        Assert.Equal("Uses their connection 'alice@contoso.com' (shared_office365) - owned by Bob Jones", items["Invoice mailer"].Why);
        Assert.Equal("Uses their connection 'alice@contoso.com' (shared_office365) - owned by Carol White", items["My approvals"].Why);
        Assert.Equal("Off", items["My approvals"].State);
        Assert.Equal("Owned by them", items["Nightly sync"].Why);
        Assert.Equal("On", items["Nightly sync"].State);

        Assert.Equal("Bound to their connection 'alice@contoso.com' (shared_office365)", items["Bob's Outlook"].Why);
        Assert.Equal("Error", items["Bob's Outlook"].State);
        Assert.Equal("No connection", items["Alice's Outlook"].State);

        Assert.Equal("Runs as them", items["Audit on update"].Why);
        Assert.Equal("Disabled", items["Audit on update"].State);
        Assert.Equal("They are its administrator", items["Service Desk"].Why);
        Assert.Null(items["Service Desk"].Item);
    }

    [Fact]
    public async Task What_it_lists_opens_as_the_component_it_is()
    {
        var items = (await Find(Handler())).Items.ToDictionary(i => i.Name);

        var flow = items["Nightly sync"].Item!;
        Assert.Equal(OwnedFlow, flow.ObjectId);
        Assert.Equal(ObjectKind.CloudFlow, DetailsTabs.KindOf(flow));
        Assert.Equal(ObjectKind.ClassicWorkflow, DetailsTabs.KindOf(items["Assign case"].Item!));
        Assert.Equal(ObjectKind.ConnectionReference, DetailsTabs.KindOf(items["Bob's Outlook"].Item!));
        Assert.Equal(ObjectKind.Plugin, DetailsTabs.KindOf(items["Audit on update"].Item!));
        Assert.Equal(ObjectKind.CanvasApp, DetailsTabs.KindOf(items["Leave requests"].Item!));
    }

    [Fact]
    public async Task A_flow_they_own_that_uses_their_connection_is_one_row_with_both_reasons()
    {
        var handler = new FakeHttpHandler()
            .OnJson(HttpMethod.Get, "workflowid,clientdata", Rows(
                new { workflowid = OwnedFlow.ToString(), clientdata = Definition("""{"name":"shared-office365-alice"}""") }));

        var flows = (await Find(Combine(handler, Handler()))).Items.Where(i => i.Kind == "Cloud flow" && i.Id == OwnedFlow).ToList();

        var flow = Assert.Single(flows);
        Assert.Equal("Owned by them; Uses their connection 'alice@contoso.com' (shared_office365) - owned by Alice Smith", flow.Why);
    }

    [Fact]
    public async Task Without_the_admin_route_only_the_connections_shared_with_you_are_checked_and_it_says_so()
    {
        var handler = new FakeHttpHandler()
            .OnError(HttpMethod.Get, AdminConnections, HttpStatusCode.Forbidden, "Not an admin")
            .OnJson(HttpMethod.Get, "Microsoft.ProcessSimple/environments/env-1/connections", Rows(
                Connection("shared-office365-alice", "alice@contoso.com", null, "Connected", upn: "ALICE@contoso.com")));
        var result = await Find(Combine(handler, Handler()));

        Assert.Equal("Only the connections shared with you could be checked - an environment admin sees them all.", result.ConnectionsNote);
        var connection = Assert.Single(result.Items, i => i.Kind == "Connection");
        Assert.Equal("Connected", connection.State);
        Assert.False(connection.IsStateBad);
    }

    [Fact]
    public async Task A_kind_that_cannot_be_read_is_listed_last_with_why_and_the_rest_still_are()
    {
        var handler = new FakeHttpHandler()
            .OnError(HttpMethod.Get, "sdkmessageprocessingsteps?", HttpStatusCode.Forbidden, "Principal lacks prvReadSdkMessageProcessingStep");

        var result = await Find(Combine(handler, Handler()));

        var failed = result.Items[^1];
        Assert.True(failed.Failed);
        Assert.Equal("Plug-in steps", failed.Kind);
        Assert.Contains("prvReadSdkMessageProcessingStep", failed.Error);
        Assert.Equal(9, result.Found);
    }

    [Fact]
    public async Task A_team_is_checked_only_for_what_it_owns()
    {
        var team = Guid.Parse("22222222-0000-0000-0000-000000000001");
        var handler = new FakeHttpHandler()
            .OnJson(HttpMethod.Get, "workflows?", Rows(Process(OwnedFlow, "Team flow", 5, 1, "Service Desk")))
            .OnJson(HttpMethod.Get, "connectionreferences?", Rows())
            .OnJson(HttpMethod.Get, "canvasapps?", Rows());

        var result = await OwnerDependents.FindAsync(Fakes.Dataverse(handler), team, isTeam: true, "env-1");

        Assert.Equal(["Team flow"], result.Items.Select(i => i.Name));
        Assert.DoesNotContain(handler.Requests, r => r.Url.Contains("connections") || r.Url.Contains("sdkmessageprocessingsteps") ||
                                                     r.Url.Contains("teams?") || r.Url.Contains("systemusers"));
        Assert.All(handler.Requests, r => Assert.Contains($"_ownerid_value eq {team}", r.Url));
    }

    [Fact]
    public async Task Without_connections_of_their_own_no_flow_definitions_are_read()
    {
        var handler = new FakeHttpHandler().OnJson(HttpMethod.Get, AdminConnections, Rows(
            Connection("shared-office365-bob", "bob@contoso.com", Guid.NewGuid().ToString(), "Connected")));

        var result = await Find(Combine(handler, Handler()));

        Assert.DoesNotContain(result.Items, i => i.Kind == "Connection");
        Assert.DoesNotContain(handler.Requests, r => r.Url.Contains("clientdata") || r.Url.Contains("category eq 5"));
    }

    [Fact]
    public async Task Without_the_environment_id_connections_cannot_be_checked()
    {
        var result = await Find(Handler(), environmentId: null);

        var failed = Assert.Single(result.Items, i => i.Failed);
        Assert.Equal("Connections", failed.Kind);
        Assert.Contains("environment id is not known", failed.Error);
    }

    [Fact]
    public void A_connection_is_theirs_by_Entra_id_or_failing_that_by_sign_in_name_or_email()
    {
        var who = new UserIdentity(AliceEntra, "alice@contoso.com", "alice.smith@contoso.com");

        Assert.True(OwnerDependents.IsMadeBy(new ConnectionInfo { Name = "a", OwnerObjectId = AliceEntra.ToString() }, who));
        Assert.False(OwnerDependents.IsMadeBy(new ConnectionInfo { Name = "b", OwnerObjectId = Guid.NewGuid().ToString(), Owner = "alice@contoso.com" }, who));
        Assert.True(OwnerDependents.IsMadeBy(new ConnectionInfo { Name = "c", Owner = "Alice@Contoso.com" }, who));
        Assert.True(OwnerDependents.IsMadeBy(new ConnectionInfo { Name = "d", OwnerEmail = "alice.smith@contoso.com" }, who));
        Assert.False(OwnerDependents.IsMadeBy(new ConnectionInfo { Name = "e" }, new UserIdentity(null, null, null)));
    }

    [Fact]
    public void A_flows_definition_names_the_connections_it_embeds_but_not_those_it_references()
    {
        const string clientData = """
            {"properties":{"connectionReferences":{
              "shared_office365":{"connection":{"connectionReferenceLogicalName":"new_outlook"}},
              "shared_sharepointonline":{"connection":{"name":"shared-sharepointonl-123"}},
              "shared_sharepointonline-1":{"connection":{"name":"SHARED-SHAREPOINTONL-123"}}
            }}}
            """;

        Assert.Equal(["shared-sharepointonl-123"], DataverseClient.EmbeddedConnectionNames(clientData));
        Assert.Empty(DataverseClient.EmbeddedConnectionNames(null));
    }

    /// <summary>The first handler's routes, then the second's for anything the first does not answer.</summary>
    private static FakeHttpHandler Combine(FakeHttpHandler first, FakeHttpHandler second) =>
        first.OnAsync(null, "", async request =>
        {
            using var invoker = new HttpMessageInvoker(second, disposeHandler: false);
            using var message = new HttpRequestMessage(request.Method, request.Uri);
            foreach (var (name, value) in request.Headers) message.Headers.TryAddWithoutValidation(name, value);
            return await invoker.SendAsync(message, CancellationToken.None);
        });
}
