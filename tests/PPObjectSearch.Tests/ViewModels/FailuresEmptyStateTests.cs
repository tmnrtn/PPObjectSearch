using System.Net;
using System.Net.Http;
using PPObjectSearch.Core;
using PPObjectSearch.Tests.Infrastructure;
using PPObjectSearch.ViewModels;

namespace PPObjectSearch.Tests.ViewModels;

/// <summary>
/// What the failures list says when it has nothing to show: that it is reading, that the read
/// failed and why, which sources a partial read reached - or that nothing failed.
/// </summary>
[Collection(nameof(PPObjectSearch.Core.ClipboardText))]
public sealed class FailuresEmptyStateTests : IDisposable
{
    private readonly Action<string> _set = ClipboardText.Set;
    private string? _copied;

    public FailuresEmptyStateTests() => ClipboardText.Set = text => _copied = text;

    public void Dispose() => ClipboardText.Set = _set;

    private static FailuresViewModel Window(FakeHttpHandler handler)
    {
        InlineSynchronizationContext.Install();
        return new FailuresViewModel(TestSessions.Connected(handler));
    }

    private static async Task<FailuresViewModel> Loaded(FakeHttpHandler handler)
    {
        var vm = Window(handler);
        await vm.LoadAsync();
        return vm;
    }

    [Fact]
    public void While_reading_the_empty_list_says_what_is_being_read() => AdminUiThread.Run(async () =>
    {
        // Every source waits on the gate, and each gets a response of its own once it opens.
        var gate = new TaskCompletionSource();
        var vm = Window(new FakeHttpHandler().OnAsync(HttpMethod.Get, "", async _ =>
        {
            await gate.Task;
            return FakeHttpHandler.Json("""{"value":[]}""");
        }));

        var load = vm.LoadAsync();

        Assert.True(vm.IsBusy);
        Assert.Equal("Reading failures…", vm.EmptyHeading);
        Assert.StartsWith("Cloud flow runs, system jobs and the plug-in trace log, from ", vm.EmptyText);

        gate.SetResult();
        await load;
        Assert.Equal("No failures", vm.EmptyHeading);
    });

    [Fact]
    public async Task When_no_source_can_be_read_the_list_says_failures_were_not_read_and_why()
    {
        var vm = await Loaded(new FakeHttpHandler().OnError(HttpMethod.Get, "", HttpStatusCode.Forbidden, "no read"));

        Assert.False(vm.HasComponents);
        Assert.Equal("Failures were not read", vm.EmptyHeading);
        Assert.Contains("cloud flow runs could not be read", vm.LoadError);
        Assert.Contains("the plug-in trace log could not be read", vm.LoadError);
        Assert.Equal(string.Empty, vm.Notes);
        Assert.Same(vm.LoadCommand, vm.RefreshCommand);
    }

    [Fact]
    public async Task A_read_that_works_again_clears_the_reason()
    {
        var failing = true;
        var handler = new FakeHttpHandler().On(HttpMethod.Get, "", _ => failing
            ? FakeHttpHandler.Json(FakeHttpHandler.ErrorJson("no read"), HttpStatusCode.Forbidden)
            : FakeHttpHandler.Json("""{"value":[]}"""));
        var vm = await Loaded(handler);
        Assert.NotEqual(string.Empty, vm.LoadError);

        failing = false;
        await vm.LoadAsync();

        Assert.Equal(string.Empty, vm.LoadError);
        Assert.Equal("No failures", vm.EmptyHeading);
    }

    [Fact]
    public async Task An_empty_list_after_a_partial_read_says_which_sources_were_read()
    {
        var vm = await Loaded(new FakeHttpHandler()
            .OnError(HttpMethod.Get, "plugintracelogs?", HttpStatusCode.Forbidden, "no read on traces")
            .OnJson(HttpMethod.Get, "", """{"value":[]}"""));

        Assert.Equal(string.Empty, vm.LoadError);
        Assert.Equal("No failures in what was read", vm.EmptyHeading);
        Assert.Equal(
            "Read cloud flow runs and system jobs - nothing failed there. The plug-in trace log could not be read; the note above says why.",
            vm.EmptyText);
        Assert.Contains("the plug-in trace log could not be read", vm.Notes);
    }

    [Fact]
    public void Sources_are_read_or_unread_by_their_notes()
    {
        var (read, unread) = FailuresViewModel.SplitSources(FailuresViewModel.SourcesFor(appInsights: true),
            ["App Insights (contoso) could not be read: 403", "Cloud flows: only the newest 5,000 failed runs were read."]);

        Assert.Equal(["cloud flow runs", "system jobs", "the plug-in trace log"], read);
        Assert.Equal(["App Insights"], unread);
        Assert.Equal("App Insights could not be read; the note above says why.", FailuresViewModel.PartlyReadText([], unread));
    }

    [Fact]
    public async Task The_failing_components_copy_as_a_table()
    {
        var vm = await Loaded(new FakeHttpHandler()
            .OnJson(HttpMethod.Get, "asyncoperations?", $$"""
                {"value":[{"name":"Escalate case","completedon":"{{DateTimeOffset.UtcNow.AddHours(-1):yyyy-MM-ddTHH:mm:ssZ}}",
                  "friendlymessage":"Owner is disabled","errorcode":-2147220891,"_workflowactivationid_value":"{{Guid.NewGuid()}}"}]}
                """)
            .OnJson(HttpMethod.Get, "", """{"value":[]}"""));
        Assert.True(vm.HasComponents);

        vm.CopyRowsCommand.Execute(null);

        Assert.StartsWith("Component\tSource\tFailures\tRuns\tFirst failed\tLast failed\tTop error", _copied);
        Assert.Equal(vm.Components.Count + 1, _copied!.Split(Environment.NewLine).Length);
        Assert.Equal("Copied 1 row as a table.", vm.Status);
    }
}
