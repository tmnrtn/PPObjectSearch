using System.Net.Http;
using PPObjectSearch.Tests.Infrastructure;
using PPObjectSearch.ViewModels;

namespace PPObjectSearch.Tests.ViewModels;

/// <summary>Audit a row's prompt: a link on its own, or a table from the list and an id.</summary>
public sealed class AuditRowPromptViewModelTests
{
    private const string Id = "0f6a1c2d-3e4f-4a5b-8c7d-9e0f1a2b3c4d";
    private const string Link = $"https://contoso.crm11.dynamics.com/main.aspx?etn=incident&id={Id}";

    [Fact]
    public void It_opens_on_the_table_used_last()
    {
        var prompt = new AuditRowPromptViewModel("incident");

        Assert.Equal("incident", prompt.TableName);
        Assert.Equal("", prompt.Link);
        Assert.Equal("", prompt.RowId);
        Assert.False(prompt.UsesLink);
    }

    [Fact]
    public void With_no_table_chosen_before_it_opens_empty()
    {
        var prompt = new AuditRowPromptViewModel();

        Assert.Equal("", prompt.Link);
        Assert.Equal("", prompt.TableName);
        Assert.Equal("", prompt.RowId);
    }

    [Fact]
    public void A_link_alone_names_the_row_and_the_table_and_id_are_ignored()
    {
        var prompt = new AuditRowPromptViewModel("account") { RowId = "not an id", Link = Link };

        Assert.True(prompt.TryGetReference(out var reference));

        Assert.Equal("incident", reference!.Table);
        Assert.Equal("contoso.crm11.dynamics.com", reference.Host);
        Assert.Equal("", prompt.Problem);
    }

    [Fact]
    public void Without_a_link_the_table_and_id_name_the_row()
    {
        var prompt = new AuditRowPromptViewModel("Incident") { RowId = Id };

        Assert.True(prompt.TryGetReference(out var reference));

        Assert.Equal("incident", reference!.Table);
        Assert.Equal(Guid.Parse(Id), reference.Id);
        Assert.Null(reference.Host);
    }

    [Fact]
    public void What_is_wrong_is_said_and_cleared_once_they_change_it()
    {
        var prompt = new AuditRowPromptViewModel("incident");

        Assert.False(prompt.TryGetReference(out _));
        Assert.Contains("Give the row's id", prompt.Problem);

        prompt.RowId = Id;
        Assert.Equal("", prompt.Problem);

        prompt.Link = "https://contoso.crm11.dynamics.com/main.aspx?pagetype=entitylist&etn=incident";
        Assert.False(prompt.TryGetReference(out _));
        Assert.Contains("not to a row", prompt.Problem);
    }

    [Fact]
    public async Task The_table_list_is_the_environments_tables_by_logical_name()
    {
        var handler = new FakeHttpHandler().OnJson(HttpMethod.Get, "EntityDefinitions", """
            {"value":[
              {"LogicalName":"incident","DisplayName":{"UserLocalizedLabel":{"Label":"Case"}},"EntitySetName":"incidents","PrimaryIdAttribute":"incidentid"},
              {"LogicalName":"account","DisplayName":{"UserLocalizedLabel":{"Label":"Account"}},"EntitySetName":"accounts","PrimaryIdAttribute":"accountid"}
            ]}
            """);
        var prompt = new AuditRowPromptViewModel();

        await prompt.LoadTablesAsync(Fakes.Dataverse(handler));

        Assert.Equal(["account", "incident"], prompt.Tables.Select(t => t.LogicalName));
    }

    [Fact]
    public async Task Without_the_table_list_the_table_can_still_be_typed()
    {
        var prompt = new AuditRowPromptViewModel("incident") { RowId = Id };

        await prompt.LoadTablesAsync(Fakes.Dataverse(new FakeHttpHandler()));

        Assert.Empty(prompt.Tables);
        Assert.True(prompt.TryGetReference(out _));
    }
    [Fact]
    public void It_says_which_tab_the_history_is_read_from()
    {
        var prompt = new AuditRowPromptViewModel("incident", "Contoso Prod", host => host == "contoso.crm11.dynamics.com" ? "Contoso Prod" : null);

        Assert.Equal("Reads from Contoso Prod", prompt.ReadsFrom);

        prompt.Link = "https://fabrikam.crm4.dynamics.com/main.aspx?etn=incident&id=" + Id;
        Assert.Equal("", prompt.ReadsFrom);
        Assert.Equal("No tab is connected to fabrikam.crm4.dynamics.com. Connecting opens a new tab and shows the history there.",
            prompt.NotConnected);

        prompt.Link = "not a link yet";
        Assert.Equal("", prompt.ReadsFrom);
        Assert.Equal("", prompt.NotConnected);
    }

    [Fact]
    public void The_environment_line_shows_the_tab_the_history_is_read_in()
    {
        var current = new object();
        var other = new object();
        var prompt = new AuditRowPromptViewModel("incident", "Contoso Prod", _ => "Fabrikam")
        {
            CurrentSession = current,
            SessionFor = host => host == "fabrikam.crm4.dynamics.com" ? other : null
        };

        Assert.Same(current, prompt.ReadsFromSession);

        prompt.Link = "https://fabrikam.crm4.dynamics.com/main.aspx?etn=incident&id=" + Id;
        Assert.Same(other, prompt.ReadsFromSession);
    }

    [Fact]
    public void A_link_no_tab_can_read_says_so_as_it_is_typed_and_the_button_connects()
    {
        var prompt = new AuditRowPromptViewModel(tabFor: _ => null) { Link = Link };

        Assert.True(prompt.CanConnect);
        Assert.Contains("No tab is connected to contoso.crm11.dynamics.com", prompt.NotConnected);
        Assert.Equal("Connect and show history", prompt.ShowLabel);

        // Not shown in a tab that cannot read it, and not called an error either.
        Assert.False(prompt.TryGetReference(out _));
        Assert.Equal("", prompt.Problem);
        Assert.Equal(Link, prompt.Link);

        Assert.True(prompt.TryConnectInstead(out var reference));
        Assert.True(prompt.ConnectRequested);
        Assert.Equal("contoso.crm11.dynamics.com", reference!.Host);
    }

    [Fact]
    public void A_link_a_tab_can_read_shows_the_history_there()
    {
        var prompt = new AuditRowPromptViewModel(tabFor: _ => "Contoso Prod") { Link = Link };

        Assert.False(prompt.CanConnect);
        Assert.Equal("Show audit history", prompt.ShowLabel);
        Assert.True(prompt.TryGetReference(out _));
    }

    [Fact]
    public void A_table_and_id_cannot_be_connected_to()
    {
        var prompt = new AuditRowPromptViewModel("incident", "Contoso Prod", _ => null) { RowId = Id };

        Assert.True(prompt.TryGetReference(out _));
        Assert.False(prompt.TryConnectInstead(out _));
        Assert.False(prompt.ConnectRequested);
    }
}
