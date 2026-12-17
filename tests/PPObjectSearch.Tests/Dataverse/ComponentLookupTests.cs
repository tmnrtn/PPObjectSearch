using System.Net;
using System.Net.Http;
using PPObjectSearch.Models;
using PPObjectSearch.Tests.Infrastructure;

namespace PPObjectSearch.Tests.Dataverse;

/// <summary>Components found by id anywhere in the environment, through the default solution's component summaries.</summary>
public class ComponentLookupTests
{
    internal static readonly Guid DefaultSolution = Guid.Parse("fd140aaf-4df4-11dd-bd17-0019b9312238");
    internal static readonly Guid Column = Guid.Parse("ca3c80fd-ff17-424a-a947-af71be3a7472");
    internal static readonly Guid PluginType = Guid.Parse("361142a9-f4ab-4e4f-bcb3-a47302afd692");

    internal const string Summaries = """
        {"value":[
          {"msdyn_objectid":"ca3c80fd-ff17-424a-a947-af71be3a7472","msdyn_componenttype":2,"msdyn_name":"ect_casepartycount",
           "msdyn_displayname":"Case Party Count","msdyn_primaryentityname":"ect_caseparty","msdyn_componenttypename":"Column"},
          {"msdyn_objectid":"361142a9-f4ab-4e4f-bcb3-a47302afd692","msdyn_componenttype":90,
           "msdyn_name":"DVSA.ECT.Plugins.CaseParty.CalculateCasePartyCount","msdyn_componenttypename":"Plug-in Type"}
        ]}
        """;

    [Fact]
    public async Task Components_are_found_in_the_default_solution_one_type_at_a_time()
    {
        var handler = new FakeHttpHandler().WithDefaultSolution().OnJson(HttpMethod.Get, "msdyn_solutioncomponentsummaries?", Summaries);

        var found = await Fakes.Dataverse(handler).FindComponentsAsync([(Column, 2), (PluginType, 90), (Column, 2)]);

        Assert.Equal(2, found.Count);
        var column = found.Single(c => c.ObjectId == Column);
        Assert.Equal("Case Party Count (ect_caseparty)", DependencyRef.NameOf(column));
        Assert.Equal("DVSA.ECT.Plugins.CaseParty.CalculateCasePartyCount", DependencyRef.NameOf(found.Single(c => c.ObjectId == PluginType)));

        var reads = handler.Requests.Where(r => r.Url.Contains("msdyn_solutioncomponentsummaries?")).Select(r => r.Url).ToList();
        Assert.Equal(2, reads.Count);
        Assert.All(reads, u => Assert.Contains($"msdyn_solutionid eq {DefaultSolution}", u));
        Assert.Contains(reads, u => u.Contains("msdyn_componenttype eq 2") && u.Contains($"msdyn_objectid eq '{Column}'"));
        Assert.Contains(reads, u => u.Contains("msdyn_componenttype eq 90") && u.Contains($"msdyn_objectid eq '{PluginType}'"));
    }

    [Fact]
    public async Task The_default_solution_is_read_once()
    {
        var handler = new FakeHttpHandler().WithDefaultSolution().OnJson(HttpMethod.Get, "msdyn_solutioncomponentsummaries?", Summaries);
        var client = Fakes.Dataverse(handler);

        await client.FindComponentsAsync([(Column, 2)]);
        await client.FindComponentsAsync([(PluginType, 90)]);

        Assert.Single(handler.Requests, r => r.Url.Contains("uniquename eq 'Default'"));
    }

    [Fact]
    public async Task Nothing_asked_for_or_no_default_solution_reads_no_components()
    {
        var none = new FakeHttpHandler();
        Assert.Empty(await Fakes.Dataverse(none).FindComponentsAsync([]));
        Assert.Empty(none.Requests);

        var missing = new FakeHttpHandler().OnJson(HttpMethod.Get, "uniquename eq 'Default'", """{"value":[]}""");
        Assert.Empty(await Fakes.Dataverse(missing).FindComponentsAsync([(Column, 2)]));
        Assert.DoesNotContain(missing.Requests, r => r.Url.Contains("msdyn_solutioncomponentsummaries"));
    }

    [Fact]
    public void A_table_is_named_by_its_label_alone_and_a_column_with_its_table()
    {
        SolutionComponentItem Item(int type, string? table) => new()
        {
            Name = "n", DisplayName = "Label", ComponentType = type, ComponentTypeName = "t", ObjectId = Guid.NewGuid(), PrimaryEntityName = table
        };

        Assert.Equal("Label", DependencyRef.NameOf(Item(1, "account")));
        Assert.Equal("Label (account)", DependencyRef.NameOf(Item(2, "account")));
        Assert.Equal("Label", DependencyRef.NameOf(Item(61, "none")));
        Assert.Equal("Label", DependencyRef.NameOf(Item(90, null)));
    }
}

internal static class ComponentLookupServing
{
    /// <summary>Answers the default solution's id.</summary>
    public static FakeHttpHandler WithDefaultSolution(this FakeHttpHandler handler) => handler
        .OnJson(HttpMethod.Get, "uniquename eq 'Default'", $$"""{"value":[{"solutionid":"{{ComponentLookupTests.DefaultSolution}}"}]}""");
}
