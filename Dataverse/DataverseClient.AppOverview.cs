using System.Text.Json;
using System.Xml.Linq;
using PPObjectSearch.Models;
using PPObjectSearch.Services;

namespace PPObjectSearch.Dataverse;

/// <summary>
/// What the sitemap's lines are worked out from: table and dashboard names, the app's own tables,
/// each table's privilege names, and the privileges of the roles the app is shared with.
/// </summary>
internal sealed record SitemapContext
{
    /// <summary>Each table's display name and plural, by logical name.</summary>
    public IReadOnlyDictionary<string, (string? Display, string? Plural)> Tables { get; init; } =
        new Dictionary<string, (string?, string?)>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Dashboard names by id, without braces.</summary>
    public IReadOnlyDictionary<string, string> Dashboards { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The logical names of the app's tables; null when they could not be read.</summary>
    public IReadOnlySet<string>? AppTables { get; init; }

    /// <summary>A table's privilege names by action - Read is prvReadActivity for every activity - for the tables read.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> TablePrivileges { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The app's roles and the privileges each holds at any depth; null when they could not be read.</summary>
    public IReadOnlyList<(string Role, IReadOnlySet<string> Privileges)>? Roles { get; init; }
}

public sealed partial class DataverseClient
{
    private const string NoneChosen = " (none chosen)";
    private const string WebResourceIdColumn = "webresourceid";
    private const string ChartKind = "Chart";
    private const string ProcessFlowKind = "Business process flow";
    private const string DashboardKind = "Dashboard";
    private const string WarningSeverity = "Warning";

    /// <summary>A component of an app as the Overview names it.</summary>
    private sealed record AppComponent(int Type, Guid ObjectId, string Kind, string Name, string? Table);

    /// <summary>What the app's parts share as they are read, then laid out in the order the tab shows them.</summary>
    private sealed class AppReading(Guid id)
    {
        public Guid Id { get; } = id;
        public Guid? UniqueId { get; set; }
        public string? UniqueName { get; set; }
        public bool IsInactive { get; set; }
        public IReadOnlyList<(Guid MetadataId, string LogicalName, string? DisplayName, string? PluralName)> Tables { get; set; } = [];
        public List<AppComponent>? Components { get; set; }
        public List<(Guid Id, string Name)>? Roles { get; set; }
        public List<(string Role, IReadOnlySet<string> Privileges)>? RolePrivileges { get; set; }
        public IReadOnlyList<OverviewTreeLine>? Sitemap { get; set; }
        public List<IReadOnlyList<string?>>? CheckerIssueRows { get; set; }
        /// <summary>For each checker issue, the components it needs that the app does not include - all of them.</summary>
        public List<IReadOnlyList<string>>? CheckerNeededRows { get; set; }
        public OverviewTable? Commands { get; set; }
        public OverviewTable? Settings { get; set; }
        public OverviewTable? Scripts { get; set; }
    }

    /// <summary>
    /// A model-driven app: its record, its components, its roles, its sitemap with why each item shows,
    /// Dataverse's app checker, its modern commands and its settings. Each is read on its own.
    /// </summary>
    private async Task ModelDrivenAppOverviewAsync(Guid id, ComponentOverview overview, Func<string, Func<Task>, Task> part, CancellationToken ct)
    {
        var app = new AppReading(id);

        await part("app", () => AppRecordAsync(app, overview, ct)).ConfigureAwait(false);
        await part("table names", async () => app.Tables = await TableNamesAsync(ct).ConfigureAwait(false)).ConfigureAwait(false);
        await part("components", () => AppComponentsAsync(app, overview, ct)).ConfigureAwait(false);
        await part("security roles", () => AppRolesAsync(app, ct)).ConfigureAwait(false);
        await part("role privileges", () => AppRolePrivilegesAsync(app, ct)).ConfigureAwait(false);
        await part("navigation", () => AppSitemapAsync(app, overview, ct)).ConfigureAwait(false);
        await part("app checker", () => AppCheckerAsync(app, ct)).ConfigureAwait(false);
        await part("commands", () => AppCommandsAsync(app, ct)).ConfigureAwait(false);
        await part("app settings", () => AppSettingsAsync(app, ct)).ConfigureAwait(false);

        AddAppParts(app, overview);
    }

    private static void AddAppParts(AppReading app, ComponentOverview overview)
    {
        if (Checks(app) is { } checks) overview.Tables.Add(checks);

        if (app.Sitemap is { } sitemap)
        {
            overview.Tables.Add(new OverviewTable
            {
                Title = "Navigation (sitemap)",
                Note = "An item that opens a table shows only to people who can read it, and an item can ask for more privileges. " +
                       "\"Hidden from\" names the app's roles that would not show an item on their own: a person's roles add up, " +
                       "including roles the app is not shared with.",
                Columns = ["Navigation", "Opens"],
                Rows = sitemap.Select(l => (IReadOnlyList<string?>)[new string(' ', l.Depth * 4) + l.Text, l.Opens]).ToList(),
                Tree = sitemap,
                AppRoles = app.Roles?.Select(r => r.Name).ToList()
            });
        }

        if (app.Components is { } components)
        {
            overview.Tables.Add(AppTablesPart(app, components));
            overview.Tables.Add(OtherComponentsPart(app, components));
        }

        if (app.Roles is { } roles) overview.Tables.Add(RolesPart(app, roles));
        if (app.Commands is { } commands) overview.Tables.Add(commands);
        if (app.Settings is { } settings) overview.Tables.Add(settings);
        if (app.Scripts is { } scripts) overview.Tables.Add(scripts);
    }

    // ---------------------------------------------------------------- the app's record

    private async Task AppRecordAsync(AppReading app, ComponentOverview overview, CancellationToken ct)
    {
        using var doc = await GetOneAsync(
            $"appmodules({app.Id})?$select=name,uniquename,description,appmoduleversion,publishedon,navigationtype,statecode," +
            "isdefault,isfeatured,webresourceid,welcomepageid,eventhandlers,appmoduleidunique", ct).ConfigureAwait(false);
        var row = doc.RootElement;

        app.UniqueName = JsonHelper.GetString(row, UniqueNameColumn);
        app.UniqueId = ParseGuid(JsonHelper.GetString(row, "appmoduleidunique"));
        app.IsInactive = JsonHelper.GetInt(row, "statecode") == 1;

        overview.Properties.Add(new("Name", JsonHelper.GetString(row, "name")));
        overview.Properties.Add(new("Unique name", app.UniqueName));
        overview.Properties.Add(new(DescriptionHeading, JsonHelper.GetString(row, "description")));
        overview.Properties.Add(new("Version", JsonHelper.GetString(row, "appmoduleversion")));
        overview.Properties.Add(new("Published", Shown(row, "publishedon")));
        overview.Properties.Add(new("Status", Shown(row, "statecode")));
        overview.Properties.Add(new("Navigation", Shown(row, "navigationtype")));
        overview.Properties.Add(new("Default app", YesNo(JsonHelper.GetBool(row, "isdefault"))));
        overview.Properties.Add(new("Featured", YesNo(JsonHelper.GetBool(row, "isfeatured"))));

        // The icon and welcome page are web resources, named by id.
        var icon = ParseGuid(JsonHelper.GetString(row, WebResourceIdColumn));
        var welcome = ParseGuid(JsonHelper.GetString(row, "welcomepageid"));
        var names = await WebResourceNamesAsync([icon, welcome], overview, ct).ConfigureAwait(false);
        overview.Properties.Add(new("Icon", icon is { } i ? names.GetValueOrDefault(i, i.ToString()) : null));
        overview.Properties.Add(new("Welcome page", welcome is { } w ? names.GetValueOrDefault(w, w.ToString()) : null));

        var handlers = JsonHelper.GetString(row, "eventhandlers");
        var scripts = AppEventHandlers(handlers);
        if (scripts is { Count: > 0 })
        {
            app.Scripts = new OverviewTable
            {
                Title = "Scripts that run with the app",
                Note = "App-wide event handlers: they run whatever page of the app is open.",
                Columns = ["Event", "Library", "Function"],
                Rows = scripts
            };
        }
        else if (!string.IsNullOrWhiteSpace(handlers) && scripts is null)
        {
            overview.Properties.Add(new("Event handlers", handlers.Length > 400 ? handlers[..400] + "…" : handlers));
        }
    }

    private static string? YesNo(bool? value) => value switch { true => "Yes", false => "No", _ => null };

    /// <summary>Web resource names by id; ids that cannot be named are left out, and a failed read is noted.</summary>
    private async Task<Dictionary<Guid, string>> WebResourceNamesAsync(IEnumerable<Guid?> ids, ComponentOverview overview, CancellationToken ct)
    {
        var wanted = ids.OfType<Guid>().Distinct().ToList();
        var names = new Dictionary<Guid, string>();
        if (wanted.Count == 0) return names;

        try
        {
            var rows = await ReadRowsAsync(
                EnvironmentUrl + ApiPath + "webresourceset?$select=webresourceid,name,displayname&$filter=" + InFilter(WebResourceIdColumn, wanted.Select(w => w.ToString())),
                row => ParseGuid(JsonHelper.GetString(row, WebResourceIdColumn)) is { } id
                    ? Tuple.Create(id, WebResourceName(row, id))
                    : null,
                ct).ConfigureAwait(false);
            foreach (var (id, name) in rows) names[id] = name;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            overview.Problems.Add("web resource names: " + ex.Message);
        }

        return names;
    }

    /// <summary>A web resource's display name with its name, else its name, else its id.</summary>
    private static string WebResourceName(JsonElement row, Guid id) =>
        JsonHelper.GetString(row, "displayname") is { Length: > 0 } display
            ? $"{display} ({JsonHelper.GetString(row, "name")})"
            : JsonHelper.GetString(row, "name") ?? id.ToString();

    /// <summary>
    /// The app-wide event handlers as event, library and function, from XML or JSON - whichever the
    /// column holds; null when it holds something else.
    /// </summary>
    internal static IReadOnlyList<IReadOnlyList<string?>>? AppEventHandlers(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        var text = raw.Trim();

        if (text.StartsWith('<'))
        {
            try
            {
                return XmlHandlers(XElement.Parse(text));
            }
            catch (System.Xml.XmlException)
            {
                return null;
            }
        }

        if (text.StartsWith('{') || text.StartsWith('['))
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                var rows = new List<IReadOnlyList<string?>>();
                JsonHandlers(doc.RootElement, null, rows, 0);
                return rows;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        return null;
    }

    private static string? Attr(XElement e, params string[] names) =>
        e.Attributes().FirstOrDefault(a => names.Contains(a.Name.LocalName, StringComparer.OrdinalIgnoreCase))?.Value;

    private static List<IReadOnlyList<string?>> XmlHandlers(XElement root) =>
        root.DescendantsAndSelf()
            .Where(e => Attr(e, "functionName", "function") is not null)
            .Select(e => (IReadOnlyList<string?>)[
                Attr(e, "eventName", "event") ?? e.Ancestors().Select(a => Attr(a, "name", "eventName")).FirstOrDefault(n => n is not null),
                Attr(e, "libraryName", "library"),
                Attr(e, "functionName", "function")])
            .ToList();

    private static void JsonHandlers(JsonElement element, string? eventName, List<IReadOnlyList<string?>> rows, int depth)
    {
        if (depth > 8) return;

        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray()) JsonHandlers(item, eventName, rows, depth + 1);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object) return;

        string? Get(params string[] names) => element.EnumerateObject()
            .Where(p => names.Contains(p.Name, StringComparer.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String)
            .Select(p => p.Value.GetString()).FirstOrDefault();

        var own = Get("eventName", "event", "name") ?? eventName;
        if (Get("functionName", "function") is { } function)
        {
            rows.Add([own, Get("libraryName", "library"), function]);
            return;
        }

        foreach (var property in element.EnumerateObject().Where(p => p.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array))
        {
            JsonHandlers(property.Value, Get("eventName", "event", "name") ?? (property.Value.ValueKind == JsonValueKind.Array ? property.Name : eventName), rows, depth + 1);
        }
    }

    // ---------------------------------------------------------------- components

    /// <summary>App component types by what a maker calls them, and where each one's name is read.</summary>
    private static readonly Dictionary<int, (string Kind, string Set, string Id, string Name, string? Table)> AppComponentSources = new()
    {
        [26] = ("View", "savedqueries", "savedqueryid", "name", "returnedtypecode"),
        [59] = (ChartKind, "savedqueryvisualizations", "savedqueryvisualizationid", "name", "primaryentitytypecode"),
        [60] = ("Form", "systemforms", "formid", "name", "objecttypecode"),
        [29] = (ProcessFlowKind, "workflows", "workflowid", "name", "primaryentity"),
        [61] = ("Web resource", "webresourceset", WebResourceIdColumn, "name", null),
        [62] = ("Sitemap", "sitemaps", "sitemapid", "sitemapname", null),
        [300] = ("Custom page", "canvasapps", "canvasappid", "displayname", null)
    };

    private async Task AppComponentsAsync(AppReading app, ComponentOverview overview, CancellationToken ct)
    {
        var components = await ReadRowsAsync(
            EnvironmentUrl + ApiPath + $"appmodulecomponents?$select=componenttype,objectid&$filter=_appmoduleidunique_value eq {app.UniqueId ?? app.Id}",
            row => Guid.TryParse(JsonHelper.GetString(row, "objectid"), out var objectId)
                ? Tuple.Create(JsonHelper.GetInt(row, ComponentTypeColumn) ?? 0, objectId, AppComponentKind(JsonHelper.GetInt(row, ComponentTypeColumn) ?? 0, Label(row, ComponentTypeColumn)))
                : null,
            ct).ConfigureAwait(false);

        // Each type's names are read on their own; a type that cannot be read keeps its ids.
        var names = new Dictionary<Guid, (string Kind, string Name, string? Table)>();
        foreach (var table in app.Tables) names[table.MetadataId] = (TableKind, table.DisplayName ?? table.LogicalName, table.LogicalName);

        var unnamed = new List<string>();
        foreach (var group in components.Where(c => c.Item1 != 1).GroupBy(c => c.Item1))
        {
            try
            {
                await ReadAppComponentNamesAsync(group.Key, group.Select(c => c.Item2), names, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                unnamed.Add($"{group.First().Item3}: {ex.Message}");
            }
        }

        if (unnamed.Count > 0) overview.Problems.Add("component names: " + string.Join("; ", unnamed));

        app.Components = components
            .Select(c => names.TryGetValue(c.Item2, out var n)
                ? new AppComponent(c.Item1, c.Item2, n.Kind, n.Name, n.Table)
                : new AppComponent(c.Item1, c.Item2, c.Item3, c.Item2.ToString(), null))
            .ToList();
    }

    /// <summary>The names of one type's app components, into <paramref name="names"/> by id; a type with nowhere to read them from is skipped.</summary>
    private async Task ReadAppComponentNamesAsync(
        int type, IEnumerable<Guid> ids, Dictionary<Guid, (string Kind, string Name, string? Table)> names, CancellationToken ct)
    {
        if (!AppComponentSources.TryGetValue(type, out var source)) return;

        var select = source.Table is null ? $"{source.Id},{source.Name}" : $"{source.Id},{source.Name},{source.Table}";
        if (type == 60) select += ",type";

        foreach (var chunk in ids.Distinct().Chunk(50))
        {
            var rows = await ReadRowsAsync(
                EnvironmentUrl + ApiPath + $"{source.Set}?$select={select}&$filter=" + InFilter(source.Id, chunk.Select(c => c.ToString())),
                row => AppComponentName(row, type, source),
                ct).ConfigureAwait(false);

            foreach (var (rowId, kind, name, table) in rows) names[rowId] = (kind, name, table == "none" ? null : table);
        }
    }

    /// <summary>One component's id, kind, name and table from a row of its type's names; null without an id.</summary>
    private static Tuple<Guid, string, string, string?>? AppComponentName(
        JsonElement row, int type, (string Kind, string Set, string Id, string Name, string? Table) source)
    {
        if (!Guid.TryParse(JsonHelper.GetString(row, source.Id), out var rowId)) return null;

        // A dashboard is a form of type Dashboard.
        var kind = type == 60 && JsonHelper.GetInt(row, "type") is 0 or 10 ? DashboardKind : source.Kind;
        var table = source.Table is null ? null : JsonHelper.GetString(row, source.Table);
        return Tuple.Create(rowId, kind, JsonHelper.GetString(row, source.Name) ?? rowId.ToString(), table);
    }

    private static string AppComponentKind(int type, string? label)
    {
        if (type == 1) return TableKind;
        return AppComponentSources.TryGetValue(type, out var source) ? source.Kind : label ?? ComponentTypes.GetName(type);
    }

    /// <summary>
    /// The app's tables, a row each with the forms, views and charts chosen for it - or All where none
    /// is, as the app then offers every one - and whether the sitemap opens it.
    /// </summary>
    private static OverviewTable AppTablesPart(AppReading app, List<AppComponent> components)
    {
        var opened = app.Sitemap?
            .Where(l => l.Opens?.StartsWith("Table: ", StringComparison.Ordinal) == true)
            .Select(l => TableIn(l.Opens!))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        string Chosen(string kind, string table, string all)
        {
            var chosen = components.Where(c => c.Kind == kind && string.Equals(c.Table, table, StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
            return chosen.Count == 0 ? all + NoneChosen : string.Join("; ", chosen);
        }

        var rows = components.Where(c => c.Kind == TableKind)
            .Select(c => c.Table ?? c.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(logical => (IReadOnlyList<string?>)[
                components.First(c => c.Kind == TableKind && string.Equals(c.Table ?? c.Name, logical, StringComparison.OrdinalIgnoreCase)).Name,
                logical,
                Chosen("Form", logical, "All forms"),
                Chosen("View", logical, "All views"),
                Chosen(ChartKind, logical, "All charts"),
                opened?.Contains(logical) switch { null => null, true => "Yes", false => "No" }])
            .OrderBy(r => r[0], StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        return new OverviewTable
        {
            Title = "Tables in the app",
            Note = "Where no form, view or chart is chosen for a table, the app offers every one the table has.",
            Columns = [TableHeading, "Logical name", "Forms", "Views", "Charts", "In navigation"],
            Rows = rows
        };
    }

    /// <summary>"Table: Case (incident)" or "Table: incident" is incident.</summary>
    private static string TableIn(string opens)
    {
        var text = opens["Table: ".Length..];
        var open = text.LastIndexOf(" (", StringComparison.Ordinal);
        return open >= 0 && text.EndsWith(')') ? text[(open + 2)..^1] : text;
    }

    /// <summary>Everything else in the app: dashboards and processes (All when none is chosen), custom pages, and parts of tables the app does not list.</summary>
    private static OverviewTable OtherComponentsPart(AppReading app, List<AppComponent> components)
    {
        var tables = components.Where(c => c.Kind == TableKind).Select(c => c.Table ?? c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var rows = components
            .Where(c => c.Kind != TableKind && (c.Kind is not ("Form" or "View" or ChartKind) || c.Table is null || !tables.Contains(c.Table)))
            .Select(c => (IReadOnlyList<string?>)[c.Kind, c.Name, c.Table])
            .ToList();

        if (!components.Exists(c => c.Kind == DashboardKind)) rows.Add([DashboardKind, "All dashboards" + NoneChosen, null]);
        if (!components.Exists(c => c.Kind == ProcessFlowKind)) rows.Add([ProcessFlowKind, "All business process flows" + NoneChosen, null]);

        var order = new[] { DashboardKind, ProcessFlowKind, "Custom page", "Web resource", "Form", "View", ChartKind, "Sitemap" };
        return new OverviewTable
        {
            Title = "Dashboards, processes and other parts",
            Note = app.Components is { Count: > 0 } ? null : "The app's components list is empty.",
            Columns = ["Kind", "Name", TableHeading],
            Rows = rows
                .OrderBy(r => Array.IndexOf(order, r[0]) is var i and >= 0 ? i : order.Length)
                .ThenBy(r => r[0], StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(r => r[2], StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(r => r[1], StringComparer.CurrentCultureIgnoreCase)
                .ToList()
        };
    }

    // ---------------------------------------------------------------- roles

    private async Task AppRolesAsync(AppReading app, CancellationToken ct)
    {
        app.Roles = (await ReadRowsAsync(
                EnvironmentUrl + ApiPath + $"appmodules({app.Id})/appmoduleroles_association?$select=roleid,name",
                row => Tuple.Create(ParseGuid(JsonHelper.GetString(row, "roleid")) ?? Guid.Empty, JsonHelper.GetString(row, "name") ?? "(unnamed role)"),
                ct).ConfigureAwait(false))
            .Select(r => (r.Item1, r.Item2))
            .OrderBy(r => r.Item2, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    /// <summary>The privileges each of the app's roles holds at any depth, by name, to say which sitemap items it shows.</summary>
    private async Task AppRolePrivilegesAsync(AppReading app, CancellationToken ct)
    {
        if (app.Roles is not { Count: > 0 } roles) return;

        var held = new List<(string, IReadOnlySet<string>)>();
        foreach (var (roleId, name) in roles.Where(r => r.Id != Guid.Empty))
        {
            var privileges = await GetRolePrivilegesAsync(roleId, ct).ConfigureAwait(false);
            held.Add((name, Held(privileges)));
        }

        app.RolePrivileges = held;
    }

    /// <summary>The names of the privileges granted at any depth.</summary>
    internal static IReadOnlySet<string> Held(IEnumerable<RolePrivilege> privileges) =>
        privileges.Where(p => p.Depth != PrivilegeDepth.None).Select(p => p.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static OverviewTable RolesPart(AppReading app, List<(Guid Id, string Name)> roles)
    {
        var items = app.Sitemap?.Where(l => l.Depth == 2).ToList();
        string? Shows(string role)
        {
            var held = app.RolePrivileges?.Where(r => r.Role == role).Select(r => r.Privileges).FirstOrDefault();
            if (items is null || held is null) return null;
            return $"{items.Count(i => i.Needs.All(n => held.Contains(n.PrivilegeName))):N0} of {items.Count:N0}";
        }

        var showsItems = items is not null && app.RolePrivileges is not null;
        return new OverviewTable
        {
            Title = "Security roles with access",
            Columns = showsItems ? ["Role", "Navigation items it shows"] : ["Role"],
            Rows = roles.Select(r => showsItems ? (IReadOnlyList<string?>)[r.Name, Shows(r.Name)] : [r.Name]).ToList()
        };
    }

    // ---------------------------------------------------------------- sitemap

    private async Task AppSitemapAsync(AppReading app, ComponentOverview overview, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(app.UniqueName)) return;

        // The app's sitemap shares its unique name.
        using var sitemaps = await GetOneAsync(
            $"sitemaps?$select=sitemapxml&$filter=sitemapnameunique eq '{Escape(app.UniqueName)}'", ct).ConfigureAwait(false);
        if (!sitemaps.RootElement.TryGetProperty(ValueProperty, out var rows) || rows.GetArrayLength() == 0 ||
            JsonHelper.GetString(rows[0], "sitemapxml") is not { Length: > 0 } xml)
        {
            return;
        }

        var entries = SitemapReader.Read(xml);

        var context = new SitemapContext
        {
            Tables = app.Tables
                .GroupBy(t => t.LogicalName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (g.First().DisplayName, g.First().PluralName), StringComparer.OrdinalIgnoreCase),
            Dashboards = await DashboardNamesAsync(entries, overview, ct).ConfigureAwait(false),
            AppTables = app.Components?.Where(c => c.Kind == TableKind).Select(c => c.Table ?? c.Name).ToHashSet(StringComparer.OrdinalIgnoreCase),
            TablePrivileges = await SitemapTablePrivilegesAsync(entries, ct).ConfigureAwait(false),
            Roles = app.RolePrivileges
        };

        app.Sitemap = SitemapLines(entries, context);
    }

    /// <summary>The names of the dashboards the sitemap opens; a failed read is noted and leaves their ids.</summary>
    private async Task<IReadOnlyDictionary<string, string>> DashboardNamesAsync(IReadOnlyList<SitemapEntry> entries, ComponentOverview overview, CancellationToken ct)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var ids = entries.Where(e => e.TargetKind == SitemapTargetKind.Dashboard && Guid.TryParse(e.Target, out _))
            .Select(e => e.Target!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (ids.Count == 0) return names;

        try
        {
            foreach (var chunk in ids.Chunk(50))
            {
                var rows = await ReadRowsAsync(
                    EnvironmentUrl + ApiPath + "systemforms?$select=formid,name&$filter=" + InFilter("formid", chunk),
                    row => JsonHelper.GetString(row, "formid") is { } id ? Tuple.Create(id, JsonHelper.GetString(row, "name") ?? id) : null,
                    ct).ConfigureAwait(false);
                foreach (var (id, name) in rows) names[id.Trim('{', '}')] = name;
            }
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            overview.Problems.Add("dashboard names: " + ex.Message);
        }

        return names;
    }

    /// <summary>
    /// The privilege names of each table the sitemap opens or names in a rule, from its metadata - a
    /// few at a time. A table that cannot be read is left out, and its names are guessed instead.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> SitemapTablePrivilegesAsync(
        IReadOnlyList<SitemapEntry> entries, CancellationToken ct)
    {
        var tables = entries
            .SelectMany(e => e.Rules.Select(r => r.Table).Prepend(e.TargetKind == SitemapTargetKind.Table ? e.Target : null))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var found = new System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        using var gate = new SemaphoreSlim(6);

        await Task.WhenAll(tables.Select(async table =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                var privileges = await GetTablePrivilegesAsync(table, ct).ConfigureAwait(false);
                found[table] = privileges.GroupBy(p => p.Action).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.OrdinalIgnoreCase);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception)
            {
                // Its names are guessed as prv + action + table.
            }
            finally
            {
                gate.Release();
            }
        })).ConfigureAwait(false);

        return found;
    }

    /// <summary>
    /// The sitemap as lines the tab draws: each titled as the app titles it, what it opens by name,
    /// the privileges it needs, and notes on its rules, the roles it is hidden from and its problems.
    /// </summary>
    internal static IReadOnlyList<OverviewTreeLine> SitemapLines(IReadOnlyList<SitemapEntry> entries, SitemapContext context)
    {
        var lines = new List<OverviewTreeLine>(entries.Count);

        foreach (var entry in entries)
        {
            lines.Add(entry.Depth < 2 ? SitemapGroupLine(entry) : SitemapItemLine(entry, context));
        }

        return lines;
    }

    /// <summary>An area or group of the sitemap as a line, with notes on its classic settings.</summary>
    private static OverviewTreeLine SitemapGroupLine(SitemapEntry entry)
    {
        var notes = new List<OverviewNote>();
        if (entry.Title is null) notes.Add(new(OverviewNoteKind.Classic, "No title - shown here by its id"));
        if (entry.Classic.Count > 0) notes.Add(new(OverviewNoteKind.Classic, "Classic settings: " + string.Join(", ", entry.Classic)));
        return new OverviewTreeLine(entry.Depth, entry.Title ?? entry.Id, null) { Notes = notes };
    }

    /// <summary>A sitemap item as a line: what it opens, the privileges it needs, and notes on its rules, the roles it is hidden from and its problems.</summary>
    private static OverviewTreeLine SitemapItemLine(SitemapEntry entry, SitemapContext context)
    {
        var notes = new List<OverviewNote>();

        var (fallback, opens) = Describe(entry, context);
        if (entry.Title is null && fallback is null) notes.Add(new(OverviewNoteKind.Classic, "No title - shown here by its id"));

        var needs = Needs(entry, context);
        if (entry.Rules.Count > 0) notes.Add(new(OverviewNoteKind.Rule, $"Needs {SitemapReader.RulesText(entry.Rules)} - set on this item"));

        if (entry.TargetKind == SitemapTargetKind.Table && context.AppTables is { } appTables && !appTables.Contains(entry.Target!))
        {
            notes.Add(new(OverviewNoteKind.Problem, $"{entry.Target} is not one of the app's tables"));
        }

        notes.AddRange(HiddenNotes(needs, context.Roles));
        if (entry.Classic.Count > 0) notes.Add(new(OverviewNoteKind.Classic, "Classic settings: " + string.Join(", ", entry.Classic)));

        return new OverviewTreeLine(2, entry.Title ?? fallback ?? entry.Id, opens) { Notes = notes, Needs = needs };
    }

    /// <summary>The title the app shows for an untitled item - a table's plural, a dashboard's or page's name - and what the item opens.</summary>
    private static (string? Fallback, string? Opens) Describe(SitemapEntry entry, SitemapContext context)
    {
        var target = entry.Target;
        switch (entry.TargetKind)
        {
            case SitemapTargetKind.Table:
                var known = context.Tables.TryGetValue(target!, out var names);
                return (known ? names.Plural ?? names.Display ?? target : target,
                    known && names.Display is { } display ? $"Table: {display} ({target})" : $"Table: {target}");

            case SitemapTargetKind.Dashboard:
                var name = context.Dashboards.GetValueOrDefault(target!);
                return (name, $"Dashboard: {name ?? target}");

            case SitemapTargetKind.CustomPage:
                return (target, $"Custom page: {target}");

            case SitemapTargetKind.WebResource:
                return (null, $"Web resource: {target}");

            case SitemapTargetKind.Url:
                return (null, target);

            default:
                return (null, null);
        }
    }

    /// <summary>What an item needs to show: Read on the table it opens, and every privilege its rules name.</summary>
    private static List<OverviewNeed> Needs(SitemapEntry entry, SitemapContext context)
    {
        var needs = new List<OverviewNeed>();

        void Add(string text, string? name)
        {
            if (name is not null && !needs.Exists(n => n.PrivilegeName.Equals(name, StringComparison.OrdinalIgnoreCase))) needs.Add(new OverviewNeed(text, name));
        }

        if (entry.TargetKind == SitemapTargetKind.Table) Add($"Read on {entry.Target}", PrivilegeName(entry.Target!, "Read", context));

        foreach (var rule in entry.Rules)
        {
            Add(rule.Text, rule.Table is null ? "prv" + rule.Privilege : PrivilegeName(rule.Table, rule.Privilege, context));
        }

        return needs;
    }

    /// <summary>
    /// A table privilege's name from the table's metadata; null when the table has no such privilege
    /// (an organization-owned table has no Assign). Without the metadata it is guessed as prv + action + table.
    /// </summary>
    private static string? PrivilegeName(string table, string action, SitemapContext context) =>
        context.TablePrivileges.TryGetValue(table, out var actions)
            ? actions.GetValueOrDefault(action)
            : $"prv{action}{table}";

    /// <summary>
    /// Which of the app's roles would not show the item on their own, and what they lack - one note
    /// for each thing lacked, or a problem when none of them shows it.
    /// </summary>
    private static IEnumerable<OverviewNote> HiddenNotes(IReadOnlyList<OverviewNeed> needs, IReadOnlyList<(string Role, IReadOnlySet<string> Privileges)>? roles)
    {
        if (needs.Count == 0 || roles is not { Count: > 0 }) yield break;

        var lacking = roles
            .Select(r => (r.Role, Missing: needs.Where(n => !r.Privileges.Contains(n.PrivilegeName)).Select(n => n.Text).ToList()))
            .Where(r => r.Missing.Count > 0)
            .ToList();

        if (lacking.Count == 0) yield break;

        if (lacking.Count == roles.Count)
        {
            var missing = lacking.SelectMany(r => r.Missing).Distinct().ToList();
            yield return new OverviewNote(OverviewNoteKind.Problem,
                $"No role the app is shared with shows it on its own - they lack {SitemapReader.JoinAnd(missing)}");
            yield break;
        }

        foreach (var group in lacking.GroupBy(r => SitemapReader.JoinAnd(r.Missing)))
        {
            yield return new OverviewNote(OverviewNoteKind.Hidden, $"Hidden from {SitemapReader.JoinAnd(group.Select(r => r.Role).ToList())} - no {group.Key}");
        }
    }

    // ---------------------------------------------------------------- checks

    /// <summary>Dataverse's app checker - the app designer's Check - by ValidateApp.</summary>
    private async Task AppCheckerAsync(AppReading app, CancellationToken ct)
    {
        using var doc = await GetOneAsync($"ValidateApp(AppModuleId={app.Id})", ct).ConfigureAwait(false);
        app.CheckerIssueRows = CheckerIssues(doc.RootElement);
        app.CheckerNeededRows = CheckerNeeded(doc.RootElement);
    }

    /// <summary>For each issue, in <see cref="CheckerIssues"/>'s order, every component it needs that the app does not include.</summary>
    internal static List<IReadOnlyList<string>> CheckerNeeded(JsonElement root)
    {
        var response = root.TryGetProperty("AppValidationResponse", out var r) ? r : root;
        if (!response.TryGetProperty("ValidationIssueList", out var list) || list.ValueKind != JsonValueKind.Array) return [];

        return list.EnumerateArray().Select(issue => (IReadOnlyList<string>)RequiredNames(issue)).ToList();
    }

    /// <summary>The components an issue says are required, by type and name, each once.</summary>
    private static List<string> RequiredNames(JsonElement issue) =>
        issue.TryGetProperty("RequiredComponents", out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Select(RequiredName).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList()
            : [];

    /// <summary>A ValidateApp response's issues as severity, message and the component it is about.</summary>
    internal static List<IReadOnlyList<string?>> CheckerIssues(JsonElement root)
    {
        var issues = new List<IReadOnlyList<string?>>();
        var response = root.TryGetProperty("AppValidationResponse", out var r) ? r : root;
        if (!response.TryGetProperty("ValidationIssueList", out var list) || list.ValueKind != JsonValueKind.Array) return issues;

        foreach (var issue in list.EnumerateArray())
        {
            var severity = JsonHelper.GetString(issue, "ErrorType") switch
            {
                "1" or "Error" => "Error",
                "2" or WarningSeverity => WarningSeverity,
                var other => other
            };

            var message = JsonHelper.GetString(issue, "Message");
            issues.Add([severity, string.IsNullOrWhiteSpace(message) ? RequiredMessage(issue) : message, CheckerComponent(issue)]);
        }

        return issues;
    }

    /// <summary>The component a ValidateApp issue is about, with its table when it has one.</summary>
    private static string? CheckerComponent(JsonElement issue)
    {
        var component = JsonHelper.GetString(issue, "DisplayName");
        if (JsonHelper.GetString(issue, "ParentEntityName") is { Length: > 0 } parent && parent != component)
        {
            component = component is null ? parent : $"{component} ({parent})";
        }

        return component;
    }

    /// <summary>
    /// What an issue with no message says: the component needs others the app does not include,
    /// listed from its RequiredComponents - else its error code.
    /// </summary>
    internal static string RequiredMessage(JsonElement issue)
    {
        var required = RequiredNames(issue);

        if (required.Count > 0)
        {
            const int Listed = 8;
            var names = string.Join(", ", required.Take(Listed)) + (required.Count > Listed ? $" and {required.Count - Listed:N0} more" : string.Empty);
            return $"Needs {(required.Count == 1 ? "a component" : $"{required.Count:N0} components")} the app does not include: {names}";
        }

        return JsonHelper.GetInt(issue, "CRMErrorCode") is { } code and not 0
            ? $"The app checker gave no message (error code 0x{code:X8})"
            : "The app checker gave no message";
    }

    /// <summary>"Table ect_offence", "View Active cases (incident)" - a required component by type and name.</summary>
    private static string? RequiredName(JsonElement component)
    {
        var name = JsonHelper.GetString(component, "DisplayName");
        if (string.IsNullOrEmpty(name))
        {
            var schema = JsonHelper.GetString(component, "SchemaName");
            name = string.IsNullOrEmpty(schema) ? JsonHelper.GetString(component, "ComponentId") : schema;
        }

        if (name is null) return null;

        if (JsonHelper.GetString(component, "ParentEntityName") is { Length: > 0 } parent && !parent.Equals(name, StringComparison.OrdinalIgnoreCase))
        {
            name = $"{name} ({parent})";
        }

        return JsonHelper.GetInt(component, "ComponentType") is { } type and not 0 ? $"{ComponentTypes.GetName(type)} {name}" : name;
    }

    /// <summary>The app checker's issues and this tab's own - an app turned off, sitemap items no role shows or that open tables the app lacks.</summary>
    private static OverviewTable? Checks(AppReading app)
    {
        // Each issue with the components it needs, so the part can list them all.
        var rows = new List<(IReadOnlyList<string?> Row, IReadOnlyList<string> Needed)>();
        if (app.IsInactive) rows.Add(([WarningSeverity, "The app is turned off (Inactive), so no one can open it", "App"], []));

        foreach (var line in app.Sitemap ?? [])
        {
            foreach (var note in line.Notes.Where(n => n.Kind == OverviewNoteKind.Problem))
            {
                rows.Add(([WarningSeverity, $"Navigation item: {note.Text}", $"Navigation: {line.Text}"], []));
            }
        }

        if (app.CheckerIssueRows is { } issues)
        {
            rows.AddRange(issues.Select((issue, i) => (issue, app.CheckerNeededRows is { } needed && i < needed.Count ? needed[i] : (IReadOnlyList<string>)[])));
        }
        else if (rows.Count == 0)
        {
            return null;
        }

        var ordered = rows.OrderBy(r => r.Row[0] == "Error" ? 0 : 1).ToList();

        return new OverviewTable
        {
            Title = "Checks",
            Note = app.CheckerIssueRows is null
                ? "The app checker could not be run, so only this tab's own checks are shown."
                : "Dataverse's app checker - the app designer's Check - and this tab's own checks of the sitemap.",
            Columns = ["Severity", "Issue", "Component"],
            Rows = ordered.Select(r => r.Row).ToList(),
            Needed = ordered.Select(r => r.Needed).ToList()
        };
    }

    // ---------------------------------------------------------------- commands and settings

    /// <summary>The app's modern commands, from the command designer: where each shows, when, and what it runs.</summary>
    private async Task AppCommandsAsync(AppReading app, CancellationToken ct)
    {
        var rows = await ReadRowsAsync(
            EnvironmentUrl + ApiPath +
            "appactions?$select=buttonlabeltext,name,location,context,contextvalue,visibilitytype,visibilityformulafunctionname," +
            "onclickeventtype,onclickeventformulafunctionname,onclickeventjavascriptfunctionname,_onclickeventjavascriptwebresourceid_value,hidden,sequence" +
            $"&$filter=_appmoduleid_value eq {app.Id} and statecode eq 0",
            row => Tuple.Create(JsonHelper.GetString(row, "sequence") is { } s && decimal.TryParse(s, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0m,
                CommandRow(row)),
            ct).ConfigureAwait(false);

        app.Commands = new OverviewTable
        {
            Title = "Commands",
            Note = "Modern commands made in the command designer for this app. Classic ribbon buttons are not listed.",
            Columns = ["Label", "Where", TableHeading, "Shown", "On select"],
            Rows = rows
                .OrderBy(r => r.Item2[2], StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Item2[1], StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Item1)
                .Select(r => r.Item2)
                .ToList()
        };
    }

    private static IReadOnlyList<string?> CommandRow(JsonElement row)
    {
        var shown = JsonHelper.GetBool(row, "hidden") == true
            ? "Hidden"
            : JsonHelper.GetInt(row, "visibilitytype") switch
            {
                1 => "When " + (JsonHelper.GetString(row, "visibilityformulafunctionname") ?? "its formula") + " is true",
                2 => "By classic rules",
                _ => "Always"
            };

        var onSelect = JsonHelper.GetInt(row, "onclickeventtype") switch
        {
            1 => "Formula: " + JsonHelper.GetString(row, "onclickeventformulafunctionname"),
            2 => $"JavaScript: {JsonHelper.GetString(row, "onclickeventjavascriptfunctionname")}" +
                 (Label(row, "_onclickeventjavascriptwebresourceid_value") is { } library ? $" in {library}" : string.Empty),
            _ => null
        };

        return [
            JsonHelper.GetString(row, "buttonlabeltext") ?? JsonHelper.GetString(row, "name"),
            Shown(row, "location"),
            JsonHelper.GetInt(row, "context") == 1 ? JsonHelper.GetString(row, "contextvalue") : "All",
            shown,
            onSelect
        ];
    }

    /// <summary>The settings this app sets for itself, beside each one's default.</summary>
    private async Task AppSettingsAsync(AppReading app, CancellationToken ct)
    {
        var values = await ReadRowsAsync(
            EnvironmentUrl + ApiPath + $"appsettings?$select=value,_settingdefinitionid_value&$filter=_parentappmoduleid_value eq {app.Id}",
            row => Tuple.Create(JsonHelper.GetString(row, "_settingdefinitionid_value"), Label(row, "_settingdefinitionid_value"), JsonHelper.GetString(row, "value")),
            ct).ConfigureAwait(false);

        var definitions = new Dictionary<string, (string? Name, string? Default)>(StringComparer.OrdinalIgnoreCase);
        var ids = values.Select(v => v.Item1).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var chunk in ids.Chunk(50))
        {
            var rows = await ReadRowsAsync(
                EnvironmentUrl + ApiPath + "settingdefinitions?$select=settingdefinitionid,uniquename,displayname,defaultvalue&$filter=" + InFilter("settingdefinitionid", chunk),
                row => JsonHelper.GetString(row, "settingdefinitionid") is { } id
                    ? Tuple.Create(id, JsonHelper.GetString(row, "displayname") ?? JsonHelper.GetString(row, UniqueNameColumn), JsonHelper.GetString(row, "defaultvalue"))
                    : null,
                ct).ConfigureAwait(false);
            foreach (var (id, name, value) in rows) definitions[id] = (name, value);
        }

        app.Settings = new OverviewTable
        {
            Title = "App settings",
            Note = "Settings this app sets for itself. Every other setting takes the environment's value, else its default.",
            Columns = ["Setting", "Value in this app", "Default"],
            Rows = values
                .Select(v =>
                {
                    var definition = v.Item1 is not null && definitions.TryGetValue(v.Item1, out var d) ? d : (null, null);
                    return (IReadOnlyList<string?>)[definition.Name ?? v.Item2 ?? v.Item1, v.Item3, definition.Default];
                })
                .OrderBy(r => r[0], StringComparer.CurrentCultureIgnoreCase)
                .ToList()
        };
    }

    // ---------------------------------------------------------------- a user's privileges

    /// <summary>
    /// The privileges a user holds at any depth through every role - their own and their teams' -
    /// and those roles' names: what a sitemap shows them.
    /// </summary>
    public async Task<UserPrivileges> GetUserPrivilegesAsync(Guid systemUserId, CancellationToken ct = default)
    {
        var assignments = new List<RoleAssignment>(await GetUserRolesAsync(systemUserId, ct).ConfigureAwait(false));
        foreach (var team in await GetUserTeamsAsync(systemUserId, ct).ConfigureAwait(false))
        {
            assignments.AddRange(await GetTeamRolesAsync(team.TeamId, team.Name, ct).ConfigureAwait(false));
        }

        var held = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var role in assignments.Select(a => a.DefinitionId).Distinct())
        {
            held.UnionWith(Held(await GetRolePrivilegesAsync(role, ct).ConfigureAwait(false)));
        }

        return new UserPrivileges(held, assignments.Select(a => a.RoleName).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }
}
