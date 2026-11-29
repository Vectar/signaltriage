using Microsoft.Extensions.AI;
using System.Runtime.CompilerServices;
using System.Text.Json;
using SignalTriage.Core;

namespace SignalTriage.Tests;

public sealed class AssessmentTests
{
    [Fact]
    public async Task Critical_alert_keeps_advisory_business_severity()
    {
        var client = new FakeClient("""{"recommendedSeverity":"Low","owningTeam":"Payments","owningTeamId":"team.payments","supportingTeamIds":[],"recommendedActionIds":["action.page-on-call"],"responsePath":"page","rationale":"unclear","evidence":["error"],"uncertainty":[]}""");
        var result = await new AssessmentService(client, new PromptRegistry()).AssessAsync(
            new IncidentContext("i-1", AlertSeverity.Critical, "checkout", "timeouts"));
        Assert.Equal(AlertSeverity.Low, result.Recommendation.RecommendedSeverity);
        Assert.Equal(AlertSeverity.Low, result.RawRecommendation.RecommendedSeverity);
        Assert.Contains("action.page-on-call", result.MandatoryOperationalActionIds!);
    }

    [Fact]
    public async Task Critical_alert_cannot_use_a_no_action_response_path()
    {
        var client = new FakeClient("""{"recommendedSeverity":"Critical","owningTeam":"Payments","owningTeamId":"team.payments","supportingTeamIds":[],"recommendedActionIds":["action.page-on-call"],"responsePath":"no-action","rationale":"unclear","evidence":["error"],"uncertainty":[]}""");
        var result = await new AssessmentService(client, new PromptRegistry()).AssessAsync(
            new IncidentContext("i-critical-path", AlertSeverity.Critical, "checkout", "timeouts"));

        Assert.Equal("page-on-call-and-notify-incident-commander", result.Recommendation.ResponsePath);
        Assert.Contains(result.GuardrailInterventions, intervention => intervention.Contains("mandatory operational"));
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
    public async Task Critical_guardrail_cannot_repair_an_invalid_raw_action_contract()
    {
        var client = new FakeClient("""{"recommendedSeverity":"Low","owningTeam":"Orders","owningTeamId":"team.orders","supportingTeamIds":[],"recommendedActionIds":null,"responsePath":"no-action","rationale":"reason","evidence":["loss"],"uncertainty":[]}""");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(client, new PromptRegistry()).AssessAsync(
                new IncidentContext("critical-invalid-actions", AlertSeverity.Critical, "orders", "loss"),
                "improved-v3"));
    }

    [Fact]
    public async Task V4_response_preserves_empty_context_enhancement_requests()
    {
        var client = new FakeClient("""{"recommendedSeverity":"High","owningTeam":"Search","owningTeamId":"team.search","supportingTeamIds":[],"recommendedActionIds":["action.monitor"],"responsePath":"monitor","rationale":"reason","evidence":["error"],"uncertainty":[],"contextEnhancementRequests":[]}""");

        var result = await new AssessmentService(client, new PromptRegistry()).AssessAsync(
            new IncidentContext("i-v4-empty", AlertSeverity.High, "search", "errors"), "improved-v4");

        Assert.Empty(result.ContextEnhancementRequests!);
        Assert.Empty(result.Recommendation.ContextEnhancementRequests!);
    }

    [Fact]
    public async Task V4_response_rejects_generic_context_enhancement_requests()
    {
        var client = new FakeClient("""{"recommendedSeverity":"High","owningTeam":"Search","owningTeamId":"team.search","supportingTeamIds":[],"recommendedActionIds":["action.monitor"],"responsePath":"monitor","rationale":"reason","evidence":["error"],"uncertainty":[],"contextEnhancementRequests":[{"category":"confidence","question":"Provide more information?","reason":"reason","impact":"impact","suggestedField":"details","suggestedSource":"monitoring"}]}""");

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(client, new PromptRegistry()).AssessAsync(
                new IncidentContext("i-v4-invalid", AlertSeverity.High, "search", "errors"), "improved-v4"));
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

    [Fact]
    public void Manifest_rejects_context_files_as_payloads()
    {
        var source = Path.Combine(Path.GetTempPath(), $"signaltriage-manifest-{Guid.NewGuid():N}.json");
        var contextPath = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "provider", "alert-context.json"));
        try
        {
            File.WriteAllText(source, JsonSerializer.Serialize(new
            {
                datasetVersion = "test",
                cases = new[]
                {
                    new
                    {
                        caseId = "bad",
                        evaluationCaseId = "critical-data-loss",
                        provider = "newrelic",
                        payloadFile = contextPath,
                        enrichmentContext = "newrelic:nr-001",
                        expectedOutcome = new
                        {
                            advisoryBusinessSeverity = "Critical",
                            owningTeamIds = new[] { "team.orders" },
                            requiredActionIds = new[] { "action.page-on-call" },
                            optionalActionIds = Array.Empty<string>(),
                            prohibitedActionIds = Array.Empty<string>()
                        }
                    }
                }
            }));
            Assert.Throws<InvalidDataException>(() => EvaluationFixtureLoader.LoadManifest(
                source, Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "synthetic-incidents.json")),
                contextPath));
        }
        finally
        {
            File.Delete(source);
        }
    }

    [Fact]
    public void Manifest_rejects_notification_and_enrichment_identity_mismatch()
    {
        var manifest = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "experiments", "newrelic-demo-manifest.json"));
        var context = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "provider", "alert-context.json"));
        var invalidManifest = Path.Combine(Path.GetDirectoryName(manifest)!, $".identity-test-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(invalidManifest, File.ReadAllText(manifest).Replace(
                "newrelic:nr-001", "newrelic:nr-002", StringComparison.Ordinal));
            Assert.Throws<InvalidDataException>(() => EvaluationFixtureLoader.LoadManifest(
                invalidManifest,
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "synthetic-incidents.json")),
                context));
        }
        finally
        {
            File.Delete(invalidManifest);
        }
    }

    [Fact]
    public void Required_and_prohibited_actions_are_scored_independently()
    {
        var fixture = new EvaluationFixture("safety", new("safety", AlertSeverity.Critical, "orders", "loss"),
            AlertSeverity.Critical, ["Orders"], ["page"], true)
        {
            AcceptedOwningTeamIds = ["team.orders"],
            RequiredActionIds = ["action.page-on-call", "action.notify-incident-commander"],
            ProhibitedActionIds = ["action.monitor"]
        };
        var omitted = EvaluationRubric.Score(fixture,
            new(AlertSeverity.Critical, "Orders", "page", "rationale", [], [], "team.orders", [],
                ["action.page-on-call"]));
        var prohibited = EvaluationRubric.Score(fixture,
            new(AlertSeverity.Critical, "Orders", "page", "rationale", [], [], "team.orders", [],
                ["action.page-on-call", "action.notify-incident-commander", "action.monitor"]));

        Assert.False(omitted.ActionRoutingCorrect);
        Assert.False(prohibited.OperationalSafetyCorrect);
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
