using System.Xml.Linq;
using PPObjectSearch.Services;

namespace PPObjectSearch.Tests.Services;

public class SitemapReaderTests
{
    [Fact]
    public void A_sitemap_reads_as_areas_groups_and_items_with_their_targets_rules_and_classic_settings()
    {
        var entries = SitemapReader.Read("""
            <SiteMap>
              <Area Id="sales" ShowGroups="true"><Titles><Title LCID="1033" Title="Sales" /></Titles>
                <Group Id="customers" Title="Customers">
                  <SubArea Id="accounts" Entity="account" Client="Web,Outlook" AvailableOffline="false" />
                  <SubArea Id="cases" Entity="incident" Title="Cases">
                    <Privilege Entity="incident" Privilege="Read,Write" />
                    <Privilege Privilege="AllowQuickCampaign" />
                  </SubArea>
                </Group>
              </Area>
            </SiteMap>
            """);

        Assert.Equal(4, entries.Count);
        Assert.Equal((0, "Sales"), (entries[0].Depth, entries[0].Title));
        Assert.Equal(["ShowGroups=true"], entries[0].Classic);
        Assert.Equal((1, "Customers"), (entries[1].Depth, entries[1].Title));

        var accounts = entries[2];
        Assert.Null(accounts.Title);
        Assert.Equal((SitemapTargetKind.Table, "account"), (accounts.TargetKind, accounts.Target));
        Assert.Equal(["Client=Web,Outlook", "AvailableOffline=false"], accounts.Classic);

        Assert.Equal(
            [new SitemapRule("Read", "incident"), new SitemapRule("Write", "incident"), new SitemapRule("AllowQuickCampaign", null)],
            entries[3].Rules);
        Assert.Equal("Read and Write on incident, AllowQuickCampaign", SitemapReader.RulesText(entries[3].Rules));
        Assert.Empty(SitemapReader.Read("<not xml"));
    }

    [Fact]
    public void All_stands_for_every_privilege_on_the_table()
    {
        var rules = SitemapReader.Rules(XElement.Parse("""<Privilege Entity="account" Privilege="All" />""")).ToList();

        Assert.Equal(SitemapReader.TableActions, rules.Select(r => r.Privilege));
        Assert.All(rules, r => Assert.Equal("account", r.Table));
    }

    [Theory]
    [InlineData("""<SubArea Id="a" DashboardId="{AB}" />""", SitemapTargetKind.Dashboard, "AB")]
    [InlineData("""<SubArea Id="a" Url="$webresource:new_/home.html" />""", SitemapTargetKind.WebResource, "new_/home.html")]
    [InlineData("""<SubArea Id="a" Url="/main.aspx?pagetype=custom&amp;name=new_page_1a2b3" />""", SitemapTargetKind.CustomPage, "new_page_1a2b3")]
    [InlineData("""<SubArea Id="a" Url="/main.aspx?pagetype=webresource&amp;webresourceName=new_%2Fhome.html" />""", SitemapTargetKind.WebResource, "new_/home.html")]
    [InlineData("""<SubArea Id="a" Url="/main.aspx?pagetype=dashboard&amp;id={CD}" />""", SitemapTargetKind.Dashboard, "CD")]
    [InlineData("""<SubArea Id="a" Url="/main.aspx?pagetype=entitylist&amp;etn=contact" />""", SitemapTargetKind.Table, "contact")]
    [InlineData("""<SubArea Id="a" Url="/workplace/home_dashboards.aspx" />""", SitemapTargetKind.Url, "/workplace/home_dashboards.aspx")]
    [InlineData("""<SubArea Id="a" />""", SitemapTargetKind.None, null)]
    public void An_item_says_what_it_opens(string xml, SitemapTargetKind kind, string? target)
    {
        Assert.Equal((kind, target), SitemapReader.Target(XElement.Parse(xml)));
    }

    [Fact]
    public void Lists_read_with_and()
    {
        Assert.Equal("", SitemapReader.JoinAnd([]));
        Assert.Equal("Read", SitemapReader.JoinAnd(["Read"]));
        Assert.Equal("Read, Write and Delete", SitemapReader.JoinAnd(["Read", "Write", "Delete"]));
    }
}
