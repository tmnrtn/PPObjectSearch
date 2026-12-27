using System.Text.Json;
using PPObjectSearch.Models;

namespace PPObjectSearch.Dataverse;

/// <summary>
/// Every plug-in assembly, type, step, image and service endpoint in the environment - what the
/// Plug-in Registration Tool lists, read for Environment admin's Plug-ins tab. Read-only.
/// </summary>
public sealed partial class DataverseClient
{
    private const string LookupLogicalName = "Microsoft.Dynamics.CRM.lookuplogicalname";
    private const string DescriptionColumn = "description";
    private const string IsManagedColumn = "ismanaged";

    /// <summary>
    /// The five lists at once; each is every row, Microsoft's included. An environment with
    /// Dynamics 365 apps holds tens of thousands of steps, so this is the slow read - the Plug-ins
    /// tab makes it only when Microsoft's are asked for.
    /// </summary>
    public async Task<PluginRegistrationSet> GetPluginRegistrationsAsync(CancellationToken ct = default)
    {
        var assemblies = ReadPluginAssembliesAsync(ct);
        var types = ReadPluginTypesAsync(null, ct);
        var steps = ReadPluginStepsAsync(null, ct);
        var images = ReadPluginStepImagesAsync(null, ct);
        var endpoints = ReadServiceEndpointRegistrationsAsync(ct);

        return new PluginRegistrationSet(
            await assemblies.ConfigureAwait(false),
            await types.ConfigureAwait(false),
            await steps.ConfigureAwait(false),
            await images.ConfigureAwait(false),
            await endpoints.ConfigureAwait(false));
    }

    /// <summary>
    /// Only what is not Microsoft's: the assemblies (a few hundred at most, read whole), then the
    /// types in those that are not Microsoft's, the steps those types and the service endpoints
    /// handle, and those steps' images - each read by id, so Dataverse's own thousands are never
    /// paged through. A step whose handler is not among them is not read.
    /// </summary>
    public async Task<PluginRegistrationSet> GetCustomPluginRegistrationsAsync(CancellationToken ct = default)
    {
        var endpointsTask = ReadServiceEndpointRegistrationsAsync(ct);
        var assemblies = (await ReadPluginAssembliesAsync(ct).ConfigureAwait(false)).Where(a => !a.IsMicrosoft).ToList();

        var types = await ReadByLookupAsync(ReadPluginTypesAsync, "_pluginassemblyid_value", assemblies.Select(a => a.Id), ct)
            .ConfigureAwait(false);
        types = types.Where(t => t.CustomizationLevel != 0).ToList();
        var endpoints = await endpointsTask.ConfigureAwait(false);

        var handlers = types.Select(t => t.Id).Concat(endpoints.Select(e => e.Id));
        var steps = await ReadByLookupAsync(ReadPluginStepsAsync, "_eventhandler_value", handlers, ct).ConfigureAwait(false);
        var images = await ReadByLookupAsync(ReadPluginStepImagesAsync, "_sdkmessageprocessingstepid_value", steps.Select(s => s.Id), ct)
            .ConfigureAwait(false);

        return new PluginRegistrationSet(assemblies, types, steps, images, endpoints);
    }

    /// <summary>
    /// The rows whose lookup is one of these ids, four requests at a time. Fifteen ids to a request
    /// keeps the longest of these URLs (the step read's) a plain GET, under the length past which it
    /// would have to go as a $batch.
    /// </summary>
    private static async Task<List<T>> ReadByLookupAsync<T>(
        Func<string?, CancellationToken, Task<IReadOnlyList<T>>> read, string lookup, IEnumerable<Guid> ids, CancellationToken ct)
    {
        using var gate = new SemaphoreSlim(4);

        var chunks = ids.Distinct().Chunk(15).Select(async chunk =>
        {
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                return await read(Uri.EscapeDataString(OrFilter(lookup, chunk)), ct).ConfigureAwait(false);
            }
            finally
            {
                gate.Release();
            }
        });

        return (await Task.WhenAll(chunks).ConfigureAwait(false)).SelectMany(rows => rows).ToList();
    }

    /// <summary>"&amp;$filter=…" when there is a filter.</summary>
    private static string FilterPart(string? filter) => filter is null ? string.Empty : "&$filter=" + filter;

    private Task<IReadOnlyList<PluginAssemblyRegistration>> ReadPluginAssembliesAsync(CancellationToken ct) =>
        ReadRowsAsync(
            EnvironmentUrl + ApiPath +
            "pluginassemblies?$select=pluginassemblyid,name,version,culture,publickeytoken,isolationmode,sourcetype,description," +
            "ismanaged,customizationlevel,createdon,modifiedon,_packageid_value&$orderby=name",
            row => Guid.TryParse(JsonHelper.GetString(row, "pluginassemblyid"), out var id)
                ? new PluginAssemblyRegistration(
                    id,
                    JsonHelper.GetString(row, "name") ?? id.ToString(),
                    JsonHelper.GetString(row, "version"),
                    JsonHelper.GetString(row, "culture"),
                    JsonHelper.GetString(row, "publickeytoken"),
                    Label(row, "isolationmode"),
                    Label(row, "sourcetype"),
                    Label(row, "_packageid_value"),
                    Blank(JsonHelper.GetString(row, DescriptionColumn)),
                    JsonHelper.GetBool(row, IsManagedColumn) == true,
                    JsonHelper.GetInt(row, "customizationlevel"),
                    JsonHelper.GetDate(row, "createdon"),
                    JsonHelper.GetDate(row, "modifiedon"))
                : null, ct);

    private Task<IReadOnlyList<PluginTypeRegistration>> ReadPluginTypesAsync(string? filter, CancellationToken ct) =>
        ReadRowsAsync(
            EnvironmentUrl + ApiPath +
            "plugintypes?$select=plugintypeid,typename,friendlyname,description,isworkflowactivity,workflowactivitygroupname," +
            "customizationlevel,_pluginassemblyid_value&$orderby=typename" + FilterPart(filter),
            row => Guid.TryParse(JsonHelper.GetString(row, "plugintypeid"), out var id)
                ? new PluginTypeRegistration(
                    id,
                    JsonHelper.GetString(row, "typename") ?? id.ToString(),
                    JsonHelper.GetString(row, "friendlyname"),
                    Blank(JsonHelper.GetString(row, DescriptionColumn)),
                    ParseGuid(JsonHelper.GetString(row, "_pluginassemblyid_value")),
                    Label(row, "_pluginassemblyid_value"),
                    JsonHelper.GetBool(row, "isworkflowactivity") == true,
                    Blank(JsonHelper.GetString(row, "workflowactivitygroupname")),
                    JsonHelper.GetInt(row, "customizationlevel"))
                : null, ct);

    private Task<IReadOnlyList<PluginStepRegistration>> ReadPluginStepsAsync(string? filter, CancellationToken ct) =>
        ReadRowsAsync(
            EnvironmentUrl + ApiPath +
            "sdkmessageprocessingsteps?$select=sdkmessageprocessingstepid,name,description,stage,mode,rank,statecode,filteringattributes," +
            "supporteddeployment,asyncautodelete,configuration,ismanaged,customizationlevel,createdon,modifiedon," +
            "_sdkmessageid_value,_eventhandler_value,_impersonatinguserid_value,_sdkmessageprocessingstepsecureconfigid_value" +
            "&$expand=sdkmessagefilterid($select=primaryobjecttypecode,secondaryobjecttypecode)" + FilterPart(filter),
            ReadStep, ct, Annotations.All);

    private static PluginStepRegistration? ReadStep(JsonElement row)
    {
        if (!Guid.TryParse(JsonHelper.GetString(row, "sdkmessageprocessingstepid"), out var id)) return null;
        var filter = row.TryGetProperty("sdkmessagefilterid", out var f) && f.ValueKind == JsonValueKind.Object ? f : default;

        return new PluginStepRegistration(
            id,
            JsonHelper.GetString(row, "name") ?? id.ToString(),
            Blank(JsonHelper.GetString(row, DescriptionColumn)),
            Label(row, "_sdkmessageid_value"),
            TableCode(JsonHelper.GetString(filter, "primaryobjecttypecode")),
            TableCode(JsonHelper.GetString(filter, "secondaryobjecttypecode")),
            JsonHelper.GetInt(row, "stage"),
            Label(row, "stage"),
            JsonHelper.GetInt(row, "mode"),
            Label(row, "mode"),
            JsonHelper.GetInt(row, "rank"),
            JsonHelper.GetInt(row, StateColumn) == 0,
            Blank(JsonHelper.GetString(row, "filteringattributes")),
            Label(row, "supporteddeployment"),
            JsonHelper.GetBool(row, "asyncautodelete"),
            Blank(JsonHelper.GetString(row, "configuration")),
            Guid.TryParse(JsonHelper.GetString(row, "_sdkmessageprocessingstepsecureconfigid_value"), out _),
            Guid.TryParse(JsonHelper.GetString(row, "_impersonatinguserid_value"), out var user) ? user : null,
            Label(row, "_impersonatinguserid_value"),
            Guid.TryParse(JsonHelper.GetString(row, "_eventhandler_value"), out var handler) ? handler : null,
            Label(row, "_eventhandler_value"),
            JsonHelper.GetString(row, "_eventhandler_value@" + LookupLogicalName),
            JsonHelper.GetBool(row, IsManagedColumn) == true,
            JsonHelper.GetInt(row, "customizationlevel"),
            JsonHelper.GetDate(row, "createdon"),
            JsonHelper.GetDate(row, "modifiedon"));
    }

    private Task<IReadOnlyList<PluginStepImageRegistration>> ReadPluginStepImagesAsync(string? filter, CancellationToken ct) =>
        ReadRowsAsync(
            EnvironmentUrl + ApiPath +
            "sdkmessageprocessingstepimages?$select=sdkmessageprocessingstepimageid,name,entityalias,imagetype,attributes," +
            "messagepropertyname,ismanaged,_sdkmessageprocessingstepid_value" + FilterPart(filter),
            row => Guid.TryParse(JsonHelper.GetString(row, "sdkmessageprocessingstepimageid"), out var id) &&
                   Guid.TryParse(JsonHelper.GetString(row, "_sdkmessageprocessingstepid_value"), out var step)
                ? new PluginStepImageRegistration(
                    id,
                    step,
                    JsonHelper.GetString(row, "name") ?? JsonHelper.GetString(row, "entityalias") ?? id.ToString(),
                    JsonHelper.GetString(row, "entityalias"),
                    JsonHelper.GetInt(row, "imagetype"),
                    Label(row, "imagetype"),
                    Blank(JsonHelper.GetString(row, "attributes")),
                    JsonHelper.GetString(row, "messagepropertyname"),
                    JsonHelper.GetBool(row, IsManagedColumn) == true)
                : null, ct);

    private Task<IReadOnlyList<ServiceEndpointRegistration>> ReadServiceEndpointRegistrationsAsync(CancellationToken ct) =>
        ReadRowsAsync(
            EnvironmentUrl + ApiPath +
            "serviceendpoints?$select=serviceendpointid,name,contract,namespaceaddress,path,url,messageformat,authtype,description,ismanaged" +
            "&$orderby=name",
            row => Guid.TryParse(JsonHelper.GetString(row, "serviceendpointid"), out var id)
                ? new ServiceEndpointRegistration(
                    id,
                    JsonHelper.GetString(row, "name") ?? id.ToString(),
                    Label(row, "contract"),
                    EndpointTarget(row),
                    Label(row, "messageformat"),
                    Label(row, "authtype"),
                    Blank(JsonHelper.GetString(row, DescriptionColumn)),
                    JsonHelper.GetBool(row, IsManagedColumn) == true)
                : null, ct);

    /// <summary>A message filter's table: "none" is a message that is not bound to one.</summary>
    private static string? TableCode(string? code) =>
        string.IsNullOrWhiteSpace(code) || string.Equals(code, "none", StringComparison.OrdinalIgnoreCase) ? null : code;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
