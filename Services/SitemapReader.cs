using System.Xml.Linq;

namespace PPObjectSearch.Services;

/// <summary>What a sitemap item opens.</summary>
public enum SitemapTargetKind
{
    None,
    Table,
    Dashboard,
    WebResource,
    CustomPage,
    Url
}

/// <summary>A privilege a sitemap item asks for in a &lt;Privilege&gt; element: Read on account, or one with no table.</summary>
public sealed record SitemapRule(string Privilege, string? Table)
{
    public string Text => Table is null ? Privilege : $"{Privilege} on {Table}";
}

/// <summary>
/// One line of a sitemap - an area (0), a group (1) or an item (2) - with what it opens, the
/// privileges it asks for, and the classic settings it carries.
/// </summary>
public sealed record SitemapEntry(int Depth, string Id, string? Title)
{
    public SitemapTargetKind TargetKind { get; init; }

    /// <summary>The table's logical name, the dashboard's id, the web resource's or custom page's name, or the address.</summary>
    public string? Target { get; init; }

    public IReadOnlyList<SitemapRule> Rules { get; init; } = [];

    /// <summary>Settings from the classic sitemap - Client, SKUs, AvailableOffline... - as name=value.</summary>
    public IReadOnlyList<string> Classic { get; init; } = [];
}

/// <summary>Reads a sitemap's XML into its areas, groups and items, top to bottom as the app shows them.</summary>
public static class SitemapReader
{
    private const string TitleName = "Title";

    /// <summary>The eight privileges a table has, in the order the role editor shows them.</summary>
    public static readonly string[] TableActions = ["Create", "Read", "Write", "Delete", "Append", "AppendTo", "Assign", "Share"];

    /// <summary>Attributes that say what an entry is or opens; every other attribute is a classic setting.</summary>
    private static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        "Id", TitleName, "Entity", "Url", "DashboardId", "Icon", "VectorIcon", "ResourceId", "DescriptionResourceId",
        "ToolTipResourseId", "ToolTipResourceId", "Description", "IntroducedVersion"
    };

    public static IReadOnlyList<SitemapEntry> Read(string xml)
    {
        var entries = new List<SitemapEntry>();
        XElement root;
        try
        {
            root = XElement.Parse(xml);
        }
        catch (System.Xml.XmlException)
        {
            return entries;
        }

        foreach (var area in root.Descendants("Area"))
        {
            entries.Add(Entry(area, 0));
            foreach (var group in area.Elements("Group"))
            {
                entries.Add(Entry(group, 1));
                foreach (var sub in group.Elements("SubArea")) entries.Add(Item(sub));
            }
        }

        return entries;
    }

    private static SitemapEntry Entry(XElement e, int depth) => new(depth, (string?)e.Attribute("Id") ?? string.Empty, Title(e))
    {
        Classic = Classic(e)
    };

    private static SitemapEntry Item(XElement sub)
    {
        var (kind, target) = Target(sub);
        return Entry(sub, 2) with
        {
            TargetKind = kind,
            Target = target,
            Rules = sub.Elements("Privilege").SelectMany(Rules).Distinct().ToList()
        };
    }

    /// <summary>An entry's title: its first localised title, else its own Title attribute; null when it has none.</summary>
    private static string? Title(XElement e)
    {
        var localised = e.Element("Titles")?.Elements(TitleName).Select(t => (string?)t.Attribute(TitleName)).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t));
        return localised ?? ((string?)e.Attribute(TitleName) is { Length: > 0 } title ? title : null);
    }

    /// <summary>What an item opens: its table, its dashboard, else what its address points at.</summary>
    internal static (SitemapTargetKind Kind, string? Target) Target(XElement sub)
    {
        if ((string?)sub.Attribute("Entity") is { Length: > 0 } entity) return (SitemapTargetKind.Table, entity);
        if ((string?)sub.Attribute("DashboardId") is { Length: > 0 } dashboard) return (SitemapTargetKind.Dashboard, dashboard.Trim('{', '}'));
        return (string?)sub.Attribute("Url") is { Length: > 0 } url ? UrlTarget(url) : (SitemapTargetKind.None, null);
    }

    /// <summary>An item's address: a web resource, a custom page, a dashboard or a table list in the app, else the address itself.</summary>
    internal static (SitemapTargetKind Kind, string Target) UrlTarget(string url)
    {
        const string WebResourcePrefix = "$webresource:";
        if (url.StartsWith(WebResourcePrefix, StringComparison.OrdinalIgnoreCase)) return (SitemapTargetKind.WebResource, url[WebResourcePrefix.Length..]);

        var query = Query(url);
        var pageType = query.GetValueOrDefault("pagetype");

        if (string.Equals(pageType, "custom", StringComparison.OrdinalIgnoreCase) && query.GetValueOrDefault("name") is { Length: > 0 } page)
            return (SitemapTargetKind.CustomPage, page);
        if (string.Equals(pageType, "webresource", StringComparison.OrdinalIgnoreCase) && query.GetValueOrDefault("webresourcename") is { Length: > 0 } resource)
            return (SitemapTargetKind.WebResource, resource);
        if (string.Equals(pageType, "dashboard", StringComparison.OrdinalIgnoreCase) && query.GetValueOrDefault("id") is { Length: > 0 } dashboard)
            return (SitemapTargetKind.Dashboard, dashboard.Trim('{', '}'));
        if (string.Equals(pageType, "entitylist", StringComparison.OrdinalIgnoreCase) && query.GetValueOrDefault("etn") is { Length: > 0 } table)
            return (SitemapTargetKind.Table, table);

        return (SitemapTargetKind.Url, url);
    }

    /// <summary>An address's query string by lower-case name; the address may be relative.</summary>
    private static Dictionary<string, string> Query(string url)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var start = url.IndexOf('?');
        if (start < 0) return values;

        foreach (var pair in url[(start + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = pair.IndexOf('=');
            if (equals <= 0) continue;
            values.TryAdd(pair[..equals].ToLowerInvariant(), Uri.UnescapeDataString(pair[(equals + 1)..]));
        }

        return values;
    }

    /// <summary>
    /// One &lt;Privilege Entity="account" Privilege="Read,Write" /&gt; element as its privileges; All
    /// stands for all eight of the table's.
    /// </summary>
    internal static IEnumerable<SitemapRule> Rules(XElement privilege)
    {
        var table = (string?)privilege.Attribute("Entity") is { Length: > 0 } entity ? entity : null;
        var names = ((string?)privilege.Attribute("Privilege") ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var name in names)
        {
            if (table is not null && name.Equals("All", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var each in TableActions) yield return new SitemapRule(each, table);
                continue;
            }

            var action = Array.Find(TableActions, a =>a.Equals(name, StringComparison.OrdinalIgnoreCase));
            yield return action is not null && table is not null ? new SitemapRule(action, table) : new SitemapRule(name, null);
        }
    }

    /// <summary>The entry's settings beyond what it is and opens, in the order written.</summary>
    private static List<string> Classic(XElement e) =>
        e.Attributes().Where(a => !Known.Contains(a.Name.LocalName)).Select(a => $"{a.Name.LocalName}={a.Value}").ToList();

    /// <summary>"Read on account, Read and Write on contact" - rules grouped by table, in the order written.</summary>
    public static string RulesText(IEnumerable<SitemapRule> rules) =>
        string.Join(", ", rules
            .GroupBy(r => r.Table ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Key.Length == 0
                ? string.Join(", ", g.Select(r => r.Privilege))
                : $"{JoinAnd(g.Select(r => r.Privilege).ToList())} on {g.Key}"));

    /// <summary>"Read", "Read and Write", "Read, Write and Delete".</summary>
    public static string JoinAnd(IReadOnlyList<string> items) => items.Count switch
    {
        0 => string.Empty,
        1 => items[0],
        _ => string.Join(", ", items.Take(items.Count - 1)) + " and " + items[^1]
    };
}
