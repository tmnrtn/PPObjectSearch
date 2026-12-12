using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PPObjectSearch.Ai;

/// <summary>
/// A local Ollama server, through its own chat API rather than its OpenAI-compatible one: only
/// the native API takes a context length, and Ollama's default is too short for most screens -
/// it would drop the start of the screen without a word. The reply streams as one JSON object
/// per line. A model that cannot use tools is asked again without them, and not offered them again.
/// </summary>
public sealed class OllamaChatClient : IAiChatClient
{
    public const string DefaultUrl = "http://localhost:11434";
    public const int DefaultContextLength = 32768;

    // JSON names used more than once in the chat API's messages and tool definitions.
    private const string ContentKey = "content";
    private const string FunctionKey = "function";

    private readonly HttpClient _http;
    private readonly Uri _baseUrl;
    private readonly string _model;
    private readonly int _contextLength;
    private bool _toolsRefused;

    public OllamaChatClient(string baseUrl, string model, int contextLength, HttpClient http)
    {
        _baseUrl = BaseUri(baseUrl);
        _model = model;
        _contextLength = contextLength;
        _http = http;
    }

    public string Label => $"Ollama · {_model}";

    public bool SupportsTools => !_toolsRefused;

    internal static Uri BaseUri(string? url)
    {
        var value = string.IsNullOrWhiteSpace(url) ? DefaultUrl : url.Trim().TrimEnd('/');
        if (!value.Contains("://", StringComparison.Ordinal)) value = "http://" + value;
        return Uri.TryCreate(value + "/", UriKind.Absolute, out var uri)
            ? uri
            : throw new AiException($"\"{url}\" isn't a URL for an Ollama server.");
    }

    public async Task<AiReply> SendAsync(AiRequest request, Action<string> onText, CancellationToken cancellationToken)
    {
        var tools = _toolsRefused ? [] : request.Tools;

        if (await SendAsync(request, tools, onText, cancellationToken) is { } reply) return reply;

        // The model takes no tools: ask again without them, and don't offer them again.
        _toolsRefused = true;
        return (await SendAsync(request, [], onText, cancellationToken))!;
    }

    /// <summary>The reply; null when tools were offered and the model does not support them.</summary>
    private async Task<AiReply?> SendAsync(AiRequest request, IReadOnlyList<AiTool> tools, Action<string> onText, CancellationToken cancellationToken)
    {
        var body = new JsonObject
        {
            ["model"] = _model,
            ["stream"] = true,
            ["messages"] = Messages(request),
            ["options"] = new JsonObject { ["num_ctx"] = _contextLength }
        };
        if (tools.Count > 0)
        {
            body["tools"] = new JsonArray(tools.Select(t => (JsonNode)new JsonObject
            {
                ["type"] = FunctionKey,
                [FunctionKey] = new JsonObject
                {
                    ["name"] = t.Name,
                    ["description"] = t.Description,
                    ["parameters"] = JsonNode.Parse(t.Schema.GetRawText())
                }
            }).ToArray());
        }

        using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(_baseUrl, "api/chat"))
        {
            Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
        };

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new AiException($"Ollama isn't answering at {_baseUrl}. Is it running?", ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                var error = ErrorMessage(await response.Content.ReadAsStringAsync(cancellationToken));
                if (tools.Count > 0 && error?.Contains("does not support tools", StringComparison.OrdinalIgnoreCase) == true) return null;
                throw new AiException(StatusError((int)response.StatusCode, error));
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await ReadStreamAsync(stream, onText, cancellationToken);
        }
    }

    /// <summary>Reads Ollama's stream: a JSON object a line, the last one marked done.</summary>
    internal static async Task<AiReply> ReadStreamAsync(Stream stream, Action<string> onText, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var text = new StringBuilder();
        var calls = new List<AiToolCall>();
        string? doneReason = null;

        while (await reader.ReadLineAsync(cancellationToken) is { } line)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;

            using var chunk = JsonDocument.Parse(line);
            var root = chunk.RootElement;

            if (root.TryGetProperty("error", out var error))
            {
                throw new AiException($"Ollama returned an error: {error}");
            }

            if (root.TryGetProperty("message", out var message)) ReadMessage(message, text, calls, onText);

            if (root.TryGetProperty("done", out var done) && done.ValueKind == JsonValueKind.True)
            {
                doneReason = root.TryGetProperty("done_reason", out var reason) ? reason.GetString() : null;
                break;
            }
        }

        return new AiReply
        {
            Stop = Stop(calls.Count, doneReason),
            Message = new AiMessage { Role = AiRole.Assistant, Text = text.ToString(), ToolCalls = calls }
        };
    }

    /// <summary>Why the answer ended: tool calls to run, the context filled, or done.</summary>
    private static AiStop Stop(int callCount, string? doneReason)
    {
        if (callCount > 0) return AiStop.ToolUse;
        return doneReason == "length" ? AiStop.Truncated : AiStop.Finished;
    }

    /// <summary>A chunk's message: a piece of the answer's text, and any tool calls it makes.</summary>
    private static void ReadMessage(JsonElement message, StringBuilder text, List<AiToolCall> calls, Action<string> onText)
    {
        if (message.TryGetProperty(ContentKey, out var content) && content.GetString() is { Length: > 0 } piece)
        {
            text.Append(piece);
            onText(piece);
        }

        if (!message.TryGetProperty("tool_calls", out var toolCalls) || toolCalls.ValueKind != JsonValueKind.Array) return;

        foreach (var call in toolCalls.EnumerateArray())
        {
            if (ToolCall(call, calls.Count) is { } read) calls.Add(read);
        }
    }

    /// <summary>One tool call; null without a function name. Ollama sends no id, so one is made up.</summary>
    private static AiToolCall? ToolCall(JsonElement call, int index)
    {
        if (!call.TryGetProperty(FunctionKey, out var function)) return null;
        var name = function.TryGetProperty("name", out var n) ? n.GetString() : null;
        if (string.IsNullOrEmpty(name)) return null;

        JsonElement arguments;
        if (!function.TryGetProperty("arguments", out var a)) arguments = JsonSerializer.SerializeToElement(new { });
        else if (a.ValueKind == JsonValueKind.String) arguments = ParseArguments(a.GetString());
        else arguments = a.Clone();

        var id = call.TryGetProperty("id", out var i) && i.GetString() is { Length: > 0 } idText ? idText : $"call_{index}";
        return new AiToolCall(id, name, arguments);
    }

    /// <summary>The models the server has, for the settings' model list.</summary>
    public static async Task<IReadOnlyList<string>> ListModelsAsync(HttpClient http, string? baseUrl, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(new Uri(BaseUri(baseUrl), "api/tags"), cancellationToken);
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        return document.RootElement.GetProperty("models").EnumerateArray()
            .Select(m => m.GetProperty("name").GetString())
            .OfType<string>()
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static JsonArray Messages(AiRequest request)
    {
        var messages = new JsonArray { new JsonObject { ["role"] = "system", [ContentKey] = request.System } };
        var names = new Dictionary<string, string>();

        foreach (var message in request.Messages)
        {
            if (message.Role == AiRole.Assistant)
            {
                var assistant = new JsonObject { ["role"] = "assistant", [ContentKey] = message.Text };
                if (message.ToolCalls.Count > 0)
                {
                    foreach (var call in message.ToolCalls) names[call.Id] = call.Name;
                    assistant["tool_calls"] = new JsonArray(message.ToolCalls.Select(c => (JsonNode)new JsonObject
                    {
                        [FunctionKey] = new JsonObject { ["name"] = c.Name, ["arguments"] = JsonNode.Parse(c.Arguments.GetRawText()) }
                    }).ToArray());
                }
                messages.Add(assistant);
            }
            else if (message.ToolResults.Count > 0)
            {
                foreach (var result in message.ToolResults)
                {
                    messages.Add(new JsonObject
                    {
                        ["role"] = "tool",
                        [ContentKey] = result.Content,
                        ["tool_name"] = names.GetValueOrDefault(result.CallId, string.Empty)
                    });
                }
            }
            else
            {
                messages.Add(new JsonObject { ["role"] = "user", [ContentKey] = message.Text });
            }
        }

        return messages;
    }

    /// <summary>What to say when Ollama turns a request down with an error status.</summary>
    private string StatusError(int status, string? error)
    {
        if (status == 404 && error?.Contains("not found", StringComparison.OrdinalIgnoreCase) == true)
        {
            return $"Ollama doesn't have the model {_model}. Pull it with: ollama pull {_model}";
        }

        var detail = error is null ? "." : $": {error}";
        return $"Ollama returned an error ({status}){detail}";
    }

    private static JsonElement ParseArguments(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? JsonSerializer.SerializeToElement(new { }) : JsonDocument.Parse(json).RootElement.Clone();
        }
        catch (JsonException)
        {
            return JsonSerializer.SerializeToElement(new { });
        }
    }

    private static string? ErrorMessage(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty("error", out var error) ? error.ToString() : null;
        }
        catch (JsonException)
        {
            return string.IsNullOrWhiteSpace(body) ? null : body.Trim();
        }
    }
}
