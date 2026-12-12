using System.Text;

namespace PPObjectSearch.AzureMonitor;

/// <summary>One thing the access check tried: what, whether it worked, and what came back.</summary>
public sealed record AzureProbeResult(string Check, bool Ok, string Detail)
{
    public string Line => $"{(Ok ? "OK" : "FAILED")} - {Check}: {Detail}";
}

/// <summary>
/// "Can this tab reach the environment's telemetry?" Asks for a token for each Azure API the
/// App Insights features use and makes one cheap call with it, so a refusal is told apart from a
/// missing role before anything relies on either. Read-only, and safe to run at any time.
/// </summary>
public static class AzureAccessProbe
{
    public const string ResourceManagerCheck = "Azure Resource Manager";
    public const string AppInsightsCheck = "Application Insights query API";

    /// <summary>
    /// Runs every check. <paramref name="appId"/> is the chosen resource's app id; without one the
    /// first resource found with an app id is queried instead, so a first run tests a query too.
    /// </summary>
    public static async Task<IReadOnlyList<AzureProbeResult>> RunAsync(
        AzureMonitorClient client, string? appId, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        var results = new List<AzureProbeResult>();
        var firstWithAppId = await ResourceManagerChecksAsync(client, results, progress, ct).ConfigureAwait(false);
        var queryTarget = appId ?? firstWithAppId?.AppId;
        var queryTargetName = appId is null ? firstWithAppId?.Name : "the chosen resource";

        progress?.Report("Checking the Application Insights query API...");
        results.Add(await TokenCheckAsync(client, AppInsightsCheck, client.Azure.AppInsightsApi, ct).ConfigureAwait(false));

        if (results[^1].Ok && queryTarget is not null)
        {
            results.Add(await QueryCheckAsync(client, queryTarget, queryTargetName, ct).ConfigureAwait(false));
        }

        return results;
    }

    /// <summary>
    /// Lists the subscriptions and the Application Insights resources in them, adding a result for
    /// each. Returns the first resource found with an app id, for the query check to try.
    /// </summary>
    private static async Task<AppInsightsComponent?> ResourceManagerChecksAsync(
        AzureMonitorClient client, List<AzureProbeResult> results, IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report("Checking Azure Resource Manager...");
        try
        {
            var subscriptions = await client.ListSubscriptionsAsync(ct).ConfigureAwait(false);
            results.Add(new(ResourceManagerCheck, true, $"{subscriptions.Count:N0} subscription{Plural(subscriptions.Count)} visible"));
            if (subscriptions.Count == 0) return null;

            progress?.Report("Listing Application Insights resources...");
            var (components, notes) = await client.ListAllComponentsAsync(progress, ct).ConfigureAwait(false);
            var detail = $"{components.Count:N0} resource{Plural(components.Count)} found";
            if (notes.Count > 0) detail += $"; {string.Join("; ", notes)}";
            results.Add(new("Application Insights resources", true, detail));

            return components.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.AppId));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (AzureMonitorException ex)
        {
            results.Add(new(ResourceManagerCheck, false, ex.Message));
            return null;
        }
    }

    private static string Plural(int count) => count == 1 ? string.Empty : "s";

    /// <summary>One cheap query against <paramref name="appId"/>, to show the account may read it.</summary>
    private static async Task<AzureProbeResult> QueryCheckAsync(AzureMonitorClient client, string appId, string? name, CancellationToken ct)
    {
        try
        {
            var now = DateTimeOffset.UtcNow;
            using var table = await client.QueryAsync(appId, "print ok = 1", now.AddHours(-1), now, ct).ConfigureAwait(false);
            return new("Query", true, $"ran against {name}");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (AzureMonitorException ex)
        {
            return new("Query", false, $"against {name}: {ex.Message}");
        }
    }

    private static async Task<AzureProbeResult> TokenCheckAsync(AzureMonitorClient client, string check, string resource, CancellationToken ct)
    {
        try
        {
            await client.GetTokenAsync(resource, ct).ConfigureAwait(false);
            return new(check, true, "token issued");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (AzureMonitorException ex)
        {
            return new(check, false, ex.Message);
        }
    }

    /// <summary>The results as plain text, for the clipboard and the log.</summary>
    public static string ToText(string environment, string signInClient, IEnumerable<AzureProbeResult> results)
    {
        var text = new StringBuilder()
            .AppendLine($"Azure access check for {environment}")
            .AppendLine($"Sign-in client: {signInClient}");

        foreach (var result in results) text.AppendLine(result.Line);
        return text.ToString();
    }
}
