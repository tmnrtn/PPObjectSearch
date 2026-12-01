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
    public void A_link_on_the_clipboard_goes_in_the_link_field_and_the_last_table_stays_for_later()
    {
        var prompt = new AuditRowPromptViewModel("account", Link);

        Assert.Equal(Link, prompt.Link);
        Assert.True(prompt.UsesLink);
        Assert.Equal("account", prompt.TableName);
    }

    [Fact]
    public void An_id_on_the_clipboard_goes_in_the_id_field_beside_the_last_table()
    {
        var prompt = new AuditRowPromptViewModel("incident", $"  {{{Id}}}  ");

        Assert.Equal(Id, prompt.RowId);
        Assert.Equal("incident", prompt.TableName);
        Assert.Equal("", prompt.Link);
    }

    [Fact]
    public void A_table_and_id_on_the_clipboard_fill_both_fields()
    {
        var prompt = new AuditRowPromptViewModel("account", $"incident {Id}");

        Assert.Equal("incident", prompt.TableName);
        Assert.Equal(Id, prompt.RowId);
    }

    [Fact]
    public void Other_text_on_the_clipboard_is_left_out()
    {
        var prompt = new AuditRowPromptViewModel(null, "Dear all, please see below");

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
}
