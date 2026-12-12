using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.Http;
using PPObjectSearch.Ai;
using PPObjectSearch.Dataverse;
using PPObjectSearch.Tests.Ai;
using PPObjectSearch.Tests.Infrastructure;
using PPObjectSearch.ViewModels;

namespace PPObjectSearch.Tests.ViewModels;

/// <summary>One environment's row in Ask AI settings: what it says, and its switch.</summary>
public sealed class AiEnvironmentChoiceTests
{
    [Fact]
    public void An_open_environment_shows_its_host_and_one_not_open_says_so()
    {
        var open = new AiEnvironmentChoice("Dev", "https://Dev.crm.dynamics.com/main.aspx", EnvironmentSku.Sandbox, true, true);
        var closed = new AiEnvironmentChoice("Old", "https://old.crm.dynamics.com", EnvironmentSku.Unknown, false, false);

        Assert.Equal("dev.crm.dynamics.com", open.Host);
        Assert.Equal("dev.crm.dynamics.com", open.Detail);
        Assert.Equal("old.crm.dynamics.com · not open", closed.Detail);
        Assert.Equal("Dev", open.Title);
        Assert.Equal(EnvironmentSku.Sandbox, open.Sku);
        Assert.True(open.WasAllowed);
    }

    [Fact]
    public void A_url_that_is_not_one_is_shown_as_it_was_given()
    {
        var choice = new AiEnvironmentChoice("Broken", "http://[broken", EnvironmentSku.Sandbox, true, true);

        Assert.Equal("http://[broken", choice.Host);
    }

    [Theory]
    [InlineData(EnvironmentSku.Production, true, "Allowed")]
    [InlineData(EnvironmentSku.Production, false, "Off: production")]
    [InlineData(EnvironmentSku.Unknown, false, "Off")]
    [InlineData(EnvironmentSku.Sandbox, false, "Off")]
    [InlineData(EnvironmentSku.Developer, true, "Allowed")]
    public void The_state_says_why_an_environment_is_off(EnvironmentSku sku, bool allowed, string state)
    {
        Assert.Equal(state, new AiEnvironmentChoice("E", "https://e.crm.dynamics.com", sku, true, allowed).State);
    }

    [Fact]
    public void Moving_the_switch_changes_the_state_but_not_what_it_was()
    {
        var choice = new AiEnvironmentChoice("Prod", "https://prod.crm.dynamics.com", EnvironmentSku.Production, true, false);
        var changed = Changes(choice);

        choice.IsAllowed = true;
        choice.IsAllowed = true;

        Assert.Equal("Allowed", choice.State);
        Assert.False(choice.WasAllowed);
        Assert.Equal(["IsAllowed", "State"], changed);
    }

    internal static List<string?> Changes(INotifyPropertyChanged source)
    {
        var changed = new List<string?>();
        source.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        return changed;
    }
}

/// <summary>
/// The Ask AI settings dialog: what it shows from the settings, testing what is on it, loading model
/// lists, and saving only when asked. Keys go to a temporary file, never the real profile.
/// </summary>
public sealed class AiSettingsViewModelTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ppos-ai-settings-" + Guid.NewGuid().ToString("N"));
    private readonly FakeHttpHandler _http = new();
    private int _saves;

    public void Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { /* a temp folder left behind is harmless */ }
    }

    private string KeysPath => Path.Combine(_folder, "ai-keys.dat");

    private AiService Service(AiSettings? settings = null) =>
        new(settings ?? new AiSettings(), () => _saves++, new AiKeyStore(KeysPath), new HttpClient(_http));

    private static AiSettingsViewModel Dialog(AiService service, IReadOnlyList<AiEnvironment>? open = null) => new(service, open);

    // ---------------------------------------------------------------- what it shows

    [Fact]
    public void It_starts_from_the_saved_settings_and_their_defaults()
    {
        var dialog = Dialog(Service(new AiSettings { Enabled = false, Provider = AiProviderKind.OpenRouter }));

        Assert.False(dialog.IsEnabled);
        Assert.Equal(AiProviderKind.OpenRouter, dialog.Provider);
        Assert.True(dialog.IsOpenRouter);
        Assert.False(dialog.IsAnthropic);
        Assert.False(dialog.IsClaudeCode);
        Assert.False(dialog.IsOllama);
        Assert.True(dialog.HasProvider);
        Assert.Equal(AiSettings.DefaultAnthropicModel, dialog.AnthropicModel);
        Assert.Equal(AiSettings.DefaultOpenRouterModel, dialog.OpenRouterModel);
        Assert.Equal(string.Empty, dialog.ClaudeCodeModel);
        Assert.Equal(string.Empty, dialog.ClaudeCodePath);
        Assert.Equal(OllamaChatClient.DefaultUrl, dialog.OllamaUrl);
        Assert.Equal(string.Empty, dialog.OllamaModel);
        Assert.Equal("32768", dialog.OllamaContextLength);
        Assert.Equal(string.Empty, dialog.AnthropicKey);
        Assert.Equal(string.Empty, dialog.OpenRouterKey);
        Assert.False(dialog.HasAnthropicKey);
        Assert.False(dialog.HasOpenRouterKey);
        Assert.Null(dialog.ModelsStatus);
        Assert.Null(dialog.OllamaStatus);
        Assert.Null(dialog.TestResult);
        Assert.False(dialog.TestFailed);
        Assert.False(dialog.IsTesting);
        Assert.Empty(dialog.Environments);
        Assert.False(dialog.HasEnvironments);
        Assert.Empty(dialog.OllamaModels);
        Assert.Equal(3, dialog.OpenRouterModels.Count);
        Assert.Contains("claude-opus-5-5", dialog.AnthropicModels);
        Assert.Contains("sonnet", dialog.ClaudeCodeModels);
    }

    [Fact]
    public void Values_chosen_before_are_shown_as_they_were_saved()
    {
        var dialog = Dialog(Service(new AiSettings
        {
            Provider = AiProviderKind.Ollama,
            AnthropicModel = "claude-haiku-5-5",
            OpenRouterModel = "openai/gpt-x",
            ClaudeCodeModel = "sonnet",
            ClaudeCodePath = "/opt/claude",
            OllamaUrl = "http://gpu-box:11434",
            OllamaModel = "qwen3",
            OllamaContextLength = 8192
        }));

        Assert.True(dialog.IsOllama);
        Assert.Equal("claude-haiku-5-5", dialog.AnthropicModel);
        Assert.Equal("openai/gpt-x", dialog.OpenRouterModel);
        Assert.Equal("sonnet", dialog.ClaudeCodeModel);
        Assert.Equal("/opt/claude", dialog.ClaudeCodePath);
        Assert.Equal("http://gpu-box:11434", dialog.OllamaUrl);
        Assert.Equal("qwen3", dialog.OllamaModel);
        Assert.Equal("8192", dialog.OllamaContextLength);
    }

    [Fact]
    public void Open_environments_come_first_then_any_with_a_choice_recorded()
    {
        var settings = new AiSettings
        {
            ExcludedEnvironments = ["test.crm.dynamics.com", "gone.crm.dynamics.com"],
            AllowedEnvironments = ["PROD.crm.dynamics.com", "kept.crm.dynamics.com"]
        };
        var dialog = Dialog(Service(settings),
        [
            new("Prod", "https://prod.crm.dynamics.com", EnvironmentSku.Production),
            new("Prod again", "https://PROD.crm.dynamics.com/main.aspx", EnvironmentSku.Production),
            new("Test", "https://test.crm.dynamics.com", EnvironmentSku.Sandbox),
            new("Dev", "https://dev.crm.dynamics.com", EnvironmentSku.Developer),
            new("Live", "https://live.crm.dynamics.com", EnvironmentSku.Production)
        ]);

        Assert.True(dialog.HasEnvironments);
        Assert.Equal(["Prod", "Test", "Dev", "Live", "gone.crm.dynamics.com", "kept.crm.dynamics.com"],
            dialog.Environments.Select(e => e.Title));
        Assert.Equal([true, false, true, false, false, true], dialog.Environments.Select(e => e.IsAllowed));
        Assert.Equal([true, true, true, true, false, false], dialog.Environments.Select(e => e.IsOpen));
        Assert.Equal("https://gone.crm.dynamics.com", dialog.Environments[4].Url);
        Assert.Equal(EnvironmentSku.Unknown, dialog.Environments[4].Sku);
    }

    [Fact]
    public void Recorded_choices_alone_are_listed_when_nothing_is_open()
    {
        var dialog = Dialog(Service(new AiSettings { AllowedEnvironments = ["prod.crm.dynamics.com"] }));

        var only = Assert.Single(dialog.Environments);
        Assert.Equal("prod.crm.dynamics.com · not open", only.Detail);
        Assert.Equal("Allowed", only.State);
    }

    // ---------------------------------------------------------------- provider and switch

    [Fact]
    public async Task Choosing_a_provider_says_which_one_and_clears_the_last_test()
    {
        var service = Service();
        service.ClientFactory = (_, _) => new ScriptedClient().Then("Connected");
        var dialog = Dialog(service);
        dialog.IsAnthropic = true;
        await dialog.TestAsync();
        Assert.NotNull(dialog.TestResult);

        var canExecute = 0;
        dialog.TestCommand.CanExecuteChanged += (_, _) => canExecute++;
        var changed = AiEnvironmentChoiceTests.Changes(dialog);

        dialog.Provider = AiProviderKind.Ollama;

        Assert.Null(dialog.TestResult);
        Assert.Equal(1, canExecute);
        Assert.Equal(["Provider", "TestResult", "IsClaudeCode", "IsAnthropic", "IsOpenRouter", "IsOllama", "HasProvider"], changed);

        changed.Clear();
        dialog.Provider = AiProviderKind.Ollama;
        Assert.Empty(changed);
    }

    [Fact]
    public void Each_provider_switch_chooses_its_provider_and_turning_one_off_does_nothing()
    {
        var dialog = Dialog(Service());
        Assert.False(dialog.HasProvider);

        dialog.IsClaudeCode = true;
        Assert.Equal(AiProviderKind.ClaudeCode, dialog.Provider);
        dialog.IsAnthropic = true;
        Assert.Equal(AiProviderKind.Anthropic, dialog.Provider);
        dialog.IsOpenRouter = true;
        Assert.Equal(AiProviderKind.OpenRouter, dialog.Provider);
        dialog.IsOllama = true;
        Assert.Equal(AiProviderKind.Ollama, dialog.Provider);

        dialog.IsOllama = false;
        dialog.IsClaudeCode = false;
        dialog.IsAnthropic = false;
        dialog.IsOpenRouter = false;
        Assert.Equal(AiProviderKind.Ollama, dialog.Provider);
    }

    [Fact]
    public void Test_needs_Ask_AI_on_and_a_provider()
    {
        var dialog = Dialog(Service(new AiSettings { Enabled = true, Provider = AiProviderKind.None }));
        var raised = 0;
        dialog.TestCommand.CanExecuteChanged += (_, _) => raised++;

        Assert.False(dialog.TestCommand.CanExecute(null));

        dialog.Provider = AiProviderKind.Anthropic;
        Assert.True(dialog.TestCommand.CanExecute(null));

        dialog.IsEnabled = false;
        Assert.False(dialog.TestCommand.CanExecute(null));
        dialog.IsEnabled = false;

        Assert.Equal(2, raised);
    }

    [Fact]
    public void Blank_values_are_kept_as_empty_text()
    {
        var dialog = Dialog(Service(new AiSettings { ClaudeCodeModel = "opus", OllamaModel = "qwen3" }));

        dialog.ClaudeCodeModel = null!;
        dialog.ClaudeCodePath = null!;
        dialog.AnthropicModel = null!;
        dialog.AnthropicKey = null!;
        dialog.OpenRouterModel = null!;
        dialog.OpenRouterKey = null!;
        dialog.OllamaUrl = null!;
        dialog.OllamaModel = null!;
        dialog.OllamaContextLength = null!;

        Assert.All(new[]
        {
            dialog.ClaudeCodeModel, dialog.ClaudeCodePath, dialog.AnthropicModel, dialog.AnthropicKey, dialog.OpenRouterModel,
            dialog.OpenRouterKey, dialog.OllamaUrl, dialog.OllamaModel, dialog.OllamaContextLength
        }, v => Assert.Equal(string.Empty, v));
    }

    // ---------------------------------------------------------------- Claude Code

    [Fact]
    public void Claude_Code_says_where_it_is_or_that_the_file_is_missing()
    {
        Directory.CreateDirectory(_folder);
        var claude = Path.Combine(_folder, "claude");
        File.WriteAllText(claude, "");
        var dialog = Dialog(Service());
        var changed = AiEnvironmentChoiceTests.Changes(dialog);

        dialog.ClaudeCodePath = claude;
        Assert.Equal($"Using {claude}", dialog.ClaudeCodeFound);

        dialog.ClaudeCodePath = claude;
        dialog.ClaudeCodePath = Path.Combine(_folder, "nothing-here");
        Assert.Equal("There's no file there.", dialog.ClaudeCodeFound);

        Assert.Equal(["ClaudeCodePath", "ClaudeCodeFound", "ClaudeCodePath", "ClaudeCodeFound"], changed);
    }

    // ---------------------------------------------------------------- test

    [Fact]
    public async Task Test_asks_the_chosen_model_with_what_is_on_the_dialog()
    {
        var service = Service(new AiSettings { Enabled = false });
        var client = new ScriptedClient().Then("  Connected \n");
        AiSettings? sent = null;
        service.ClientFactory = (settings, _) => { sent = settings; return client; };
        var dialog = Dialog(service);
        dialog.Provider = AiProviderKind.Ollama;
        dialog.OllamaUrl = " http://gpu-box:11434 ";
        dialog.OllamaModel = " qwen3 ";
        dialog.OllamaContextLength = "8192";
        dialog.ClaudeCodeModel = "  ";
        dialog.ClaudeCodePath = " /opt/claude ";
        dialog.AnthropicModel = "claude-haiku-5-5";
        dialog.OpenRouterModel = "";

        await dialog.TestCommand.ExecuteAsync(null);

        Assert.Equal("Scripted answered: Connected", dialog.TestResult);
        Assert.False(dialog.TestFailed);
        Assert.False(dialog.IsTesting);
        var request = Assert.Single(client.Requests);
        Assert.Contains("Connected", request.Messages[0].Text);

        // The draft is on, whatever the switch says, so a test can be run before turning it on.
        Assert.NotNull(sent);
        Assert.True(sent.Enabled);
        Assert.Equal(AiProviderKind.Ollama, sent.Provider);
        Assert.Equal("http://gpu-box:11434", sent.OllamaUrl);
        Assert.Equal("qwen3", sent.OllamaModel);
        Assert.Equal(8192, sent.OllamaContextLength);
        Assert.Null(sent.ClaudeCodeModel);
        Assert.Equal("/opt/claude", sent.ClaudeCodePath);
        Assert.Equal("claude-haiku-5-5", sent.AnthropicModel);
        Assert.Null(sent.OpenRouterModel);
        Assert.False(service.Settings.Enabled);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public async Task While_testing_the_test_cannot_be_started_again()
    {
        var service = Service(new AiSettings { Provider = AiProviderKind.Anthropic });
        AiSettingsViewModel? dialog = null;
        bool? testingDuring = null, canTestDuring = null;
        service.ClientFactory = (_, _) => new ScriptedClient().Then(_ =>
        {
            testingDuring = dialog!.IsTesting;
            canTestDuring = dialog.TestCommand.CanExecute(null);
            return new AiReply { Message = new AiMessage { Role = AiRole.Assistant, Text = "Connected" } };
        });
        dialog = Dialog(service);

        await dialog.TestAsync();

        Assert.True(testingDuring);
        Assert.False(canTestDuring);
        Assert.False(dialog.IsTesting);
        Assert.True(dialog.TestCommand.CanExecute(null));
    }

    [Fact]
    public async Task Overlapping_tests_stay_testing_until_the_last_ends()
    {
        var service = Service(new AiSettings { Provider = AiProviderKind.Anthropic });
        var client = new WaitingClient();
        service.ClientFactory = (_, _) => client;
        var dialog = Dialog(service);
        var canExecute = 0;
        dialog.TestCommand.CanExecuteChanged += (_, _) => canExecute++;

        var first = dialog.TestAsync();
        var second = dialog.TestAsync();
        Assert.True(dialog.IsTesting);
        Assert.Equal(1, canExecute);

        client.Answer.SetResult(new AiReply { Message = new AiMessage { Role = AiRole.Assistant, Text = "Connected" } });
        await Task.WhenAll(first, second);

        Assert.False(dialog.IsTesting);
        Assert.Equal("Waiting answered: Connected", dialog.TestResult);
    }

    private sealed class WaitingClient : IAiChatClient
    {
        public TaskCompletionSource<AiReply> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Label => "Waiting";
        public bool SupportsTools => false;
        public Task<AiReply> SendAsync(AiRequest request, Action<string> onText, CancellationToken cancellationToken) => Answer.Task;
    }

    [Fact]
    public async Task A_missing_key_is_said_as_the_test_result()
    {
        var dialog = Dialog(Service(new AiSettings { Provider = AiProviderKind.Anthropic }));

        await dialog.TestAsync();

        Assert.True(dialog.TestFailed);
        Assert.Equal("Add a Claude API key in Ask AI settings.", dialog.TestResult);
        Assert.False(dialog.IsTesting);
    }

    [Fact]
    public async Task A_typed_OpenRouter_key_is_tried_before_it_is_saved()
    {
        _http.OnError(HttpMethod.Post, "chat/completions", HttpStatusCode.Unauthorized, "bad key");
        var dialog = Dialog(Service(new AiSettings { Provider = AiProviderKind.OpenRouter }));
        dialog.OpenRouterKey = " sk-or-typed ";

        await dialog.TestAsync();

        Assert.Equal("Bearer sk-or-typed", Assert.Single(_http.Requests).Authorization);
        Assert.True(dialog.TestFailed);
        Assert.Equal("OpenRouter turned the API key down. Check it in Ask AI settings.", dialog.TestResult);
        Assert.False(File.Exists(KeysPath));
    }

    [Fact]
    public async Task A_provider_without_a_key_is_tested_without_one()
    {
        var dialog = Dialog(Service(new AiSettings { Provider = AiProviderKind.Ollama }));

        await dialog.TestAsync();

        Assert.True(dialog.TestFailed);
        Assert.Equal("Choose an Ollama model in Ask AI settings.", dialog.TestResult);
    }

    [Fact]
    public async Task No_answer_in_time_says_so()
    {
        var dialog = Throwing(new OperationCanceledException());

        await dialog.TestAsync();

        Assert.True(dialog.TestFailed);
        Assert.Equal("No answer within two minutes.", dialog.TestResult);
    }

    [Fact]
    public async Task A_network_failure_is_shown_as_it_is()
    {
        var dialog = Throwing(new HttpRequestException("No such host is known."));

        await dialog.TestAsync();

        Assert.True(dialog.TestFailed);
        Assert.Equal("No such host is known.", dialog.TestResult);
        Assert.False(dialog.IsTesting);
    }

    [Fact]
    public async Task Any_other_failure_is_not_swallowed_but_the_test_still_ends()
    {
        var dialog = Throwing(new InvalidOperationException("bug"));

        await Assert.ThrowsAsync<InvalidOperationException>(dialog.TestAsync);

        Assert.False(dialog.IsTesting);
        Assert.False(dialog.TestFailed);
    }

    private AiSettingsViewModel Throwing(Exception ex)
    {
        var service = Service(new AiSettings { Provider = AiProviderKind.Anthropic });
        service.ClientFactory = (_, _) => new ScriptedClient().Then(_ => throw ex);
        return Dialog(service);
    }

    // ---------------------------------------------------------------- model lists

    [Fact]
    public async Task OpenRouter_models_are_loaded_in_order()
    {
        _http.OnJson(HttpMethod.Get, "openrouter.ai/api/v1/models", """{"data":[{"id":"z-ai/glm"},{"id":"anthropic/claude"},{"id":null}]}""");
        var dialog = Dialog(Service());

        await dialog.LoadOpenRouterModelsCommand.ExecuteAsync(null);

        Assert.Equal(["anthropic/claude", "z-ai/glm"], dialog.OpenRouterModels);
        Assert.Equal("2 models", dialog.ModelsStatus);
    }

    [Theory]
    [InlineData("""{"data":[{"id":"a"}]}""", HttpStatusCode.InternalServerError)]
    [InlineData("""{"models":[]}""", HttpStatusCode.OK)]
    [InlineData("not json", HttpStatusCode.OK)]
    public async Task An_OpenRouter_list_that_fails_keeps_the_models_there_were(string json, HttpStatusCode status)
    {
        _http.OnJson(HttpMethod.Get, "models", json, status);
        var dialog = Dialog(Service());

        await dialog.LoadOpenRouterModelsCommand.ExecuteAsync(null);

        Assert.StartsWith("The list couldn't be loaded: ", dialog.ModelsStatus);
        Assert.Equal(3, dialog.OpenRouterModels.Count);
    }

    [Fact]
    public async Task Ollama_models_are_loaded_and_the_first_chosen_when_none_was()
    {
        _http.OnJson(HttpMethod.Get, "gpu-box:11434/api/tags", """{"models":[{"name":"qwen3"},{"name":"llama3.1"}]}""");
        var dialog = Dialog(Service(new AiSettings { OllamaUrl = "http://gpu-box:11434" }));
        dialog.OllamaModels.Add("stale");

        await dialog.LoadOllamaModelsCommand.ExecuteAsync(null);

        Assert.Equal(["llama3.1", "qwen3"], dialog.OllamaModels);
        Assert.Equal("llama3.1", dialog.OllamaModel);
        Assert.Equal("2 models", dialog.OllamaStatus);
    }

    [Fact]
    public async Task A_model_already_chosen_is_kept_when_Ollama_models_load()
    {
        _http.OnJson(HttpMethod.Get, "api/tags", """{"models":[{"name":"llama3.1"}]}""");
        var dialog = Dialog(Service(new AiSettings { OllamaModel = "qwen3" }));

        await dialog.LoadOllamaModelsAsync();

        Assert.Equal("qwen3", dialog.OllamaModel);
        Assert.Equal("1 models", dialog.OllamaStatus);
    }

    [Fact]
    public async Task An_Ollama_server_with_no_models_says_how_to_get_one()
    {
        _http.OnJson(HttpMethod.Get, "api/tags", """{"models":[]}""");
        var dialog = Dialog(Service());

        await dialog.LoadOllamaModelsAsync();

        Assert.Empty(dialog.OllamaModels);
        Assert.Equal(string.Empty, dialog.OllamaModel);
        Assert.Equal("The server has no models yet: ollama pull one.", dialog.OllamaStatus);
    }

    [Theory]
    [InlineData("http://localhost:11434", """{"models":[]}""", HttpStatusCode.ServiceUnavailable)]
    [InlineData("http://localhost:11434", """{"data":[]}""", HttpStatusCode.OK)]
    [InlineData("http://localhost:11434", "<html>", HttpStatusCode.OK)]
    [InlineData("http://[broken", """{"models":[]}""", HttpStatusCode.OK)]
    public async Task An_Ollama_server_that_does_not_answer_is_named(string url, string json, HttpStatusCode status)
    {
        _http.OnJson(HttpMethod.Get, "api/tags", json, status);
        var dialog = Dialog(Service());
        dialog.OllamaUrl = url;

        await dialog.LoadOllamaModelsAsync();

        Assert.StartsWith($"Ollama didn't answer at {url}: ", dialog.OllamaStatus);
        Assert.Empty(dialog.OllamaModels);
    }

    // ---------------------------------------------------------------- keys

    [Theory]
    [InlineData(null)]
    [InlineData(42)]
    [InlineData("NotAProvider")]
    public void Key_commands_ignore_anything_but_a_provider_name(object? parameter)
    {
        var dialog = Dialog(Service());
        dialog.AnthropicKey = "sk-ant-typed";

        dialog.RemoveKeyCommand.Execute(parameter);
        dialog.ReplaceKeyCommand.Execute(parameter);

        Assert.Equal("sk-ant-typed", dialog.AnthropicKey);
    }

    [Fact]
    public void Removing_a_key_clears_what_was_typed()
    {
        var dialog = Dialog(Service());
        dialog.AnthropicKey = "sk-ant-typed";
        dialog.OpenRouterKey = "sk-or-typed";

        dialog.RemoveKeyCommand.Execute("Anthropic");
        Assert.Equal(string.Empty, dialog.AnthropicKey);
        Assert.Equal("sk-or-typed", dialog.OpenRouterKey);

        dialog.RemoveKeyCommand.Execute("OpenRouter");
        dialog.RemoveKeyCommand.Execute("Ollama");
        Assert.Equal(string.Empty, dialog.OpenRouterKey);
        Assert.False(dialog.HasAnthropicKey);
        Assert.False(dialog.HasOpenRouterKey);

        dialog.ReplaceKeyCommand.Execute("Anthropic");
        dialog.ReplaceKeyCommand.Execute("OpenRouter");
        dialog.ReplaceKeyCommand.Execute("Ollama");
        Assert.False(dialog.HasAnthropicKey);

        // Removing keys when there are none leaves no file behind.
        dialog.Save();
        Assert.False(File.Exists(KeysPath));
    }

    [Fact]
    public void Saved_keys_show_as_saved_until_replaced_or_removed()
    {
        // The key store is DPAPI, Windows' own: elsewhere there is nothing saved to show.
        if (!OperatingSystem.IsWindows()) return;

        var service = Service(new AiSettings { Provider = AiProviderKind.Anthropic });
        service.Keys.Set(AiProviderKind.Anthropic, "sk-ant-saved");
        service.Keys.Set(AiProviderKind.OpenRouter, "sk-or-saved");
        var dialog = Dialog(service);
        Assert.True(dialog.HasAnthropicKey);
        Assert.True(dialog.HasOpenRouterKey);

        dialog.ReplaceKeyCommand.Execute("Anthropic");
        Assert.False(dialog.HasAnthropicKey);
        Assert.True(dialog.HasOpenRouterKey);
        dialog.ReplaceKeyCommand.Execute("OpenRouter");
        Assert.False(dialog.HasOpenRouterKey);

        // Replacing without typing anything keeps the saved key.
        dialog.Save();
        Assert.Equal("sk-ant-saved", service.Keys.Get(AiProviderKind.Anthropic));

        dialog.AnthropicKey = " sk-ant-new ";
        dialog.RemoveKeyCommand.Execute("OpenRouter");
        dialog.Save();

        Assert.Equal("sk-ant-new", service.Keys.Get(AiProviderKind.Anthropic));
        Assert.Null(service.Keys.Get(AiProviderKind.OpenRouter));

        dialog.OpenRouterKey = "sk-or-new";
        dialog.Save();
        Assert.Equal("sk-or-new", service.Keys.Get(AiProviderKind.OpenRouter));
    }

    // ---------------------------------------------------------------- save

    [Fact]
    public void Nothing_changes_until_Save()
    {
        var service = Service();
        var dialog = Dialog(service);

        dialog.Provider = AiProviderKind.ClaudeCode;
        dialog.ClaudeCodeModel = "opus";
        dialog.IsEnabled = false;

        Assert.Equal(AiProviderKind.None, service.Settings.Provider);
        Assert.True(service.Settings.Enabled);
        Assert.Equal(0, _saves);
    }

    [Fact]
    public void Save_writes_the_dialog_into_the_settings_and_saves_them()
    {
        var service = Service(new AiSettings { OllamaUrl = "http://old:11434", OllamaContextLength = 4096 });
        var changed = 0;
        service.Changed += (_, _) => changed++;
        var dialog = Dialog(service);
        dialog.IsEnabled = false;
        dialog.Provider = AiProviderKind.ClaudeCode;
        dialog.AnthropicModel = " claude-sonnet-5-5 ";
        dialog.OpenRouterModel = "anthropic/claude-haiku-5.5";
        dialog.ClaudeCodeModel = "opus";
        dialog.ClaudeCodePath = " ";
        dialog.OllamaUrl = OllamaChatClient.DefaultUrl;
        dialog.OllamaModel = "qwen3";
        dialog.OllamaContextLength = "0";

        dialog.Save();

        var s = service.Settings;
        Assert.False(s.Enabled);
        Assert.Equal(AiProviderKind.ClaudeCode, s.Provider);
        Assert.Equal("claude-sonnet-5-5", s.AnthropicModel);
        Assert.Equal("anthropic/claude-haiku-5.5", s.OpenRouterModel);
        Assert.Equal("opus", s.ClaudeCodeModel);
        Assert.Null(s.ClaudeCodePath);
        Assert.Null(s.OllamaUrl);
        Assert.Equal("qwen3", s.OllamaModel);
        Assert.Null(s.OllamaContextLength);
        Assert.Equal(1, _saves);
        Assert.Equal(1, changed);
    }

    [Theory]
    [InlineData("", null, null)]
    [InlineData("   ", null, null)]
    [InlineData("http://gpu-box:11434", "http://gpu-box:11434", null)]
    public void An_Ollama_url_is_kept_only_when_it_is_not_the_default(string url, string? savedUrl, int? savedLength)
    {
        var service = Service();
        var dialog = Dialog(service);
        dialog.OllamaUrl = url;

        dialog.Save();

        Assert.Equal(savedUrl, service.Settings.OllamaUrl);
        Assert.Equal(savedLength, service.Settings.OllamaContextLength);
    }

    [Theory]
    [InlineData("many", null)]
    [InlineData("-5", null)]
    [InlineData("0", null)]
    [InlineData("32768", null)]
    [InlineData("65536", 65536)]
    public void A_context_length_is_kept_only_when_it_is_a_positive_number_other_than_the_default(string typed, int? saved)
    {
        var service = Service();
        var dialog = Dialog(service);
        dialog.OllamaContextLength = typed;

        dialog.Save();

        Assert.Equal(saved, service.Settings.OllamaContextLength);
    }

    [Fact]
    public void Save_records_only_the_switches_that_moved()
    {
        var settings = new AiSettings
        {
            ExcludedEnvironments = ["old.crm.dynamics.com"],
            AllowedEnvironments = ["kept.crm.dynamics.com"]
        };
        var service = Service(settings);
        var dialog = Dialog(service,
        [
            new("Prod", "https://prod.crm.dynamics.com", EnvironmentSku.Production),
            new("Dev", "https://dev.crm.dynamics.com", EnvironmentSku.Developer),
            new("Test", "https://test.crm.dynamics.com", EnvironmentSku.Sandbox)
        ]);
        var choice = dialog.Environments.ToDictionary(e => e.Title);

        choice["Prod"].IsAllowed = true;
        choice["Dev"].IsAllowed = false;
        choice["old.crm.dynamics.com"].IsAllowed = true;
        choice["kept.crm.dynamics.com"].IsAllowed = false;
        choice["Test"].IsAllowed = false;
        choice["Test"].IsAllowed = true;

        dialog.Save();

        Assert.Equal(["prod.crm.dynamics.com", "old.crm.dynamics.com"], settings.AllowedEnvironments);
        Assert.Equal(["dev.crm.dynamics.com", "kept.crm.dynamics.com"], settings.ExcludedEnvironments);
        Assert.True(settings.IsEnvironmentAllowed("https://test.crm.dynamics.com", EnvironmentSku.Sandbox));
    }
}

/// <summary>Where Claude Code is found when no path is given: these change PATH, so they run alone.</summary>
[CollectionDefinition(nameof(AiSettingsClaudeCodeSearchTests), DisableParallelization = true)]
public sealed class AiSettingsClaudeCodeSearchCollection;

[Collection(nameof(AiSettingsClaudeCodeSearchTests))]
public sealed class AiSettingsClaudeCodeSearchTests : IDisposable
{
    private readonly string _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ppos-claude-" + Guid.NewGuid().ToString("N"))).FullName;
    private readonly string? _path = Environment.GetEnvironmentVariable("PATH");

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("PATH", _path);
        try { Directory.Delete(_folder, recursive: true); } catch (IOException) { /* a temp folder left behind is harmless */ }
    }

    private static AiSettingsViewModel Dialog() =>
        new(new AiService(new AiSettings(), () => { }, new AiKeyStore(Path.Combine(Path.GetTempPath(), $"keys-{Guid.NewGuid():N}.dat"))));

    [Fact]
    public void Claude_Code_on_the_PATH_is_found_without_a_path()
    {
        var claude = Path.Combine(_folder, OperatingSystem.IsWindows() ? "claude.exe" : "claude");
        File.WriteAllText(claude, "");
        Environment.SetEnvironmentVariable("PATH", _folder);

        Assert.Equal($"Using {claude}", Dialog().ClaudeCodeFound);
    }

    [Fact]
    public void Claude_Code_that_is_nowhere_says_how_to_get_it()
    {
        Environment.SetEnvironmentVariable("PATH", _folder);

        // Claude Code installed in its usual place on this machine would be found there instead.
        if (ClaudeCodeChatClient.Find(null) is not null) return;

        Assert.Equal("Claude Code wasn't found. Install it from code.claude.com, or say where claude is.", Dialog().ClaudeCodeFound);
    }
}
