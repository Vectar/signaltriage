using Microsoft.Extensions.AI;
using System.Runtime.CompilerServices;
using SignalTriage.Core;

namespace SignalTriage.Tests;

public sealed class AssessmentTests
{
    [Fact]
    public async Task Critical_alert_is_never_downgraded()
    {
        var client = new FakeClient("""{"recommendedSeverity":"Low","owningTeam":"Payments","responsePath":"page","rationale":"unclear","evidence":["error"],"uncertainty":[]}""");
        var result = await new AssessmentService(client, new PromptRegistry()).AssessAsync(
            new IncidentContext("i-1", AlertSeverity.Critical, "checkout", "timeouts"));
        Assert.Equal(AlertSeverity.Critical, result.Recommendation.RecommendedSeverity);
        Assert.Equal(AlertSeverity.Low, result.RawRecommendation.RecommendedSeverity);
        Assert.True(result.GuardrailApplied);
    }

    [Fact]
    public async Task Invalid_json_is_reported()
    {
        var client = new FakeClient("not json");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(client, new PromptRegistry()).AssessAsync(
                new IncidentContext("i-2", AlertSeverity.High, "search", "errors")));
    }

    [Fact]
    public void Prompt_selection_is_versioned_and_hashed()
    {
        var registry = new PromptRegistry();
        var improved = registry.Get("improved-v1");
        Assert.NotEqual(improved.Hash, registry.Get("baseline-v1").Hash);
        Assert.Throws<ArgumentException>(() => registry.Get("missing"));
    }

    private sealed class FakeClient(string text) : IChatClient
    {
        public ChatClientMetadata Metadata => new("fake");
        public void Dispose() { }
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text)));

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, text);
            await Task.CompletedTask;
        }
    }
}
