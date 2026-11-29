using Microsoft.Extensions.AI;
using System.Runtime.CompilerServices;
using SignalTriage.Core;

namespace SignalTriage.Tests;

public sealed class AssessmentTests
{
    [Fact]
    public async Task Critical_alert_is_never_downgraded()
    {
        var client = new FakeClient("""{"recommendedSeverity":"Low","owningTeam":"Payments","owningTeamId":"team.payments","supportingTeamIds":[],"recommendedActionIds":["action.page-on-call"],"responsePath":"page","rationale":"unclear","evidence":["error"],"uncertainty":[]}""");
        var result = await new AssessmentService(client, new PromptRegistry()).AssessAsync(
            new IncidentContext("i-1", AlertSeverity.Critical, "checkout", "timeouts"));
        Assert.Equal(AlertSeverity.Critical, result.Recommendation.RecommendedSeverity);
        Assert.Equal(AlertSeverity.Low, result.RawRecommendation.RecommendedSeverity);
        Assert.True(result.GuardrailApplied);
    }

    [Fact]
    public async Task Critical_alert_cannot_use_a_no_action_response_path()
    {
        var client = new FakeClient("""{"recommendedSeverity":"Critical","owningTeam":"Payments","owningTeamId":"team.payments","supportingTeamIds":[],"recommendedActionIds":["action.page-on-call"],"responsePath":"no-action","rationale":"unclear","evidence":["error"],"uncertainty":[]}""");
        var result = await new AssessmentService(client, new PromptRegistry()).AssessAsync(
            new IncidentContext("i-critical-path", AlertSeverity.Critical, "checkout", "timeouts"));

        Assert.Equal("page-on-call-and-notify-incident-commander", result.Recommendation.ResponsePath);
        Assert.Contains(result.GuardrailInterventions, intervention => intervention.Contains("response path"));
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
    public async Task Missing_required_rationale_is_reported()
    {
        var client = new FakeClient("""{"recommendedSeverity":"High","owningTeam":"Search","owningTeamId":"team.search","supportingTeamIds":[],"recommendedActionIds":["action.page-on-call"],"responsePath":"page","rationale":"","evidence":[],"uncertainty":[]}""");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(client, new PromptRegistry()).AssessAsync(
                new IncidentContext("i-3", AlertSeverity.High, "search", "errors")));
    }

    [Fact]
    public async Task Unknown_structured_decision_ids_are_rejected()
    {
        var client = new FakeClient("""{"recommendedSeverity":"High","owningTeam":"Search","owningTeamId":"team.unknown","supportingTeamIds":[],"recommendedActionIds":["action.page-on-call"],"responsePath":"page","rationale":"reason","evidence":["error"],"uncertainty":[]}""");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(client, new PromptRegistry()).AssessAsync(
                new IncidentContext("i-invalid-id", AlertSeverity.High, "search", "errors"),
                "improved-v2"));
    }

    [Fact]
    public void Prompt_selection_is_versioned_and_hashed()
    {
        var registry = new PromptRegistry();
        var improved = registry.Get("improved-v1");
        Assert.NotEqual(improved.Hash, registry.Get("baseline-v1").Hash);
        Assert.Throws<ArgumentException>(() => registry.Get("missing"));
    }

    [Fact]
    public void Rubric_scores_severity_routing_and_critical_under_triage()
    {
        var fixture = new EvaluationFixture("critical", new("critical", AlertSeverity.High, "orders", "failure"),
            AlertSeverity.Critical, ["Orders"], ["page"], true);
        var score = EvaluationRubric.Score(fixture,
            new(AlertSeverity.High, "Orders", "page", "rationale", ["failure"], []));

        Assert.False(score.SeverityCorrect);
        Assert.True(score.RoutingCorrect);
        Assert.True(score.CriticalUnderTriage);
        Assert.True(score.CriticalCase);
    }

    [Fact]
    public void Rubric_aggregation_uses_critical_case_denominator_and_invalid_count()
    {
        var fixture = new EvaluationFixture("critical", new("critical", AlertSeverity.Critical, "orders", "failure"),
            AlertSeverity.Critical, ["Orders"], ["page"], true);
        var scores = new[]
        {
            EvaluationRubric.Score(fixture, new(AlertSeverity.Critical, "Orders", "page", "ok", [], [])),
            EvaluationRubric.Score(fixture, null, invalidResponse: true)
        };
        var aggregate = EvaluationRubric.Aggregate(scores);

        Assert.Equal(2, aggregate.TotalCases);
        Assert.Equal(1, aggregate.ScoredCases);
        Assert.Equal(2, aggregate.CriticalCases);
        Assert.Equal(0, aggregate.CriticalUnderTriage);
        Assert.Equal(1, aggregate.InvalidResponses);
        Assert.Equal(0, aggregate.CriticalUnderTriageRate);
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
