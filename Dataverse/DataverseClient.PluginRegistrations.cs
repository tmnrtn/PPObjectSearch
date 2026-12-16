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

    /// <summary>The five lists at once; each is every row, Microsoft's included.</summary>
    public async Task<PluginRegistrationSet> GetPluginRegistrationsAsync(CancellationToken ct = default)
    {
        var assemblies = ReadPluginAssembliesAsync(ct);
        var types = ReadPluginTypesAsync(ct);
        var steps = ReadPluginStepsAsync(ct);
        var images = ReadPluginStepImagesAsync(ct);
        var endpoints = ReadServiceEndpointRegistrationsAsync(ct);

        return new PluginRegistrationSet(
            await assemblies.ConfigureAwait(false),
            await types.ConfigureAwait(false),
            await steps.ConfigureAwait(false),
            await images.ConfigureAwait(false),
            await endpoints.ConfigureAwait(false));
    }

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
                    Blank(JsonHelper.GetString(row, "description")),
                    JsonHelper.GetBool(row, "ismanaged") == true,
                    JsonHelper.GetInt(row, "customizationlevel"),
                    JsonHelper.GetDate(row, "createdon"),
                    JsonHelper.GetDate(row, "modifiedon"))
                : null, ct);

    private Task<IReadOnlyList<PluginTypeRegistration>> ReadPluginTypesAsync(CancellationToken ct) =>
        ReadRowsAsync(
            EnvironmentUrl + ApiPath +
            "plugintypes?$select=plugintypeid,typename,friendlyname,description,isworkflowactivity,workflowactivitygroupname," +
            "customizationlevel,_pluginassemblyid_value&$orderby=typename",
            row => Guid.TryParse(JsonHelper.GetString(row, "plugintypeid"), out var id)
                ? new PluginTypeRegistration(
                    id,
                    JsonHelper.GetString(row, "typename") ?? id.ToString(),
                    JsonHelper.GetString(row, "friendlyname"),
                    Blank(JsonHelper.GetString(row, "description")),
                    Guid.TryParse(JsonHelper.GetString(row, "_pluginassemblyid_value"), out var assembly) ? assembly : null,
                    Label(row, "_pluginassemblyid_value"),
                    JsonHelper.GetBool(row, "isworkflowactivity") == true,
                    Blank(JsonHelper.GetString(row, "workflowactivitygroupname")),
                    JsonHelper.GetInt(row, "customizationlevel"))
                : null, ct);

    private Task<IReadOnlyList<PluginStepRegistration>> ReadPluginStepsAsync(CancellationToken ct) =>
        ReadRowsAsync(
            EnvironmentUrl + ApiPath +
            "sdkmessageprocessingsteps?$select=sdkmessageprocessingstepid,name,description,stage,mode,rank,statecode,filteringattributes," +
            "supporteddeployment,asyncautodelete,configuration,ismanaged,customizationlevel,createdon,modifiedon," +
            "_sdkmessageid_value,_eventhandler_value,_impersonatinguserid_value,_sdkmessageprocessingstepsecureconfigid_value" +
            "&$expand=sdkmessagefilterid($select=primaryobjecttypecode,secondaryobjecttypecode)",
            ReadStep, ct, Annotations.All);

    private static PluginStepRegistration? ReadStep(JsonElement row)
    {
        if (!Guid.TryParse(JsonHelper.GetString(row, "sdkmessageprocessingstepid"), out var id)) return null;
        var filter = row.TryGetProperty("sdkmessagefilterid", out var f) && f.ValueKind == JsonValueKind.Object ? f : default;

        return new PluginStepRegistration(
            id,
            JsonHelper.GetString(row, "name") ?? id.ToString(),
            Blank(JsonHelper.GetString(row, "description")),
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
            JsonHelper.GetBool(row, "ismanaged") == true,
            JsonHelper.GetInt(row, "customizationlevel"),
            JsonHelper.GetDate(row, "createdon"),
            JsonHelper.GetDate(row, "modifiedon"));
    }

    private Task<IReadOnlyList<PluginStepImageRegistration>> ReadPluginStepImagesAsync(CancellationToken ct) =>
        ReadRowsAsync(
            EnvironmentUrl + ApiPath +
            "sdkmessageprocessingstepimages?$select=sdkmessageprocessingstepimageid,name,entityalias,imagetype,attributes," +
            "messagepropertyname,ismanaged,_sdkmessageprocessingstepid_value",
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
                    JsonHelper.GetBool(row, "ismanaged") == true)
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
                    Blank(JsonHelper.GetString(row, "description")),
                    JsonHelper.GetBool(row, "ismanaged") == true)
                : null, ct);

    /// <summary>A message filter's table: "none" is a message that is not bound to one.</summary>
    private static string? TableCode(string? code) =>
        string.IsNullOrWhiteSpace(code) || string.Equals(code, "none", StringComparison.OrdinalIgnoreCase) ? null : code;

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}
