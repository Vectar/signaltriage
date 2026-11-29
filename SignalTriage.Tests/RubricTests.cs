using System.Runtime.CompilerServices;
using System.Text;
using Microsoft.Extensions.AI;
using SignalTriage.Core;

namespace SignalTriage.Tests;

public sealed class RubricTests
{
    [Fact]
    public void Rubric_loader_hashes_file_content()
    {
        var path = Path.Combine(Path.GetTempPath(), $"rubric-{Guid.NewGuid():N}.json");
        try
        {
            File.WriteAllText(path, """
                {"rubricId":"test","version":"1","name":"Test","description":"Test",
                 "criteria":[{"criterionId":"c1","name":"C1","description":"C1",
                 "evaluationMethod":"deterministic","evaluatorId":"deterministic-v1",
                 "maximumScore":1,"passingScore":1,"evaluationTarget":"final"}]}
                """);
            var rubric = RubricDefinitionLoader.Load(path);
            Assert.Equal(64, rubric.ContentHash.Length);
            Assert.Equal("test", rubric.RubricId);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Deterministic_criterion_records_expected_and_actual_values()
    {
        var criterion = new RubricCriterionDefinition("advisory-business-severity-correctness",
            "Severity", "Severity", "deterministic", "deterministic-v1", 1, 1,
            EvaluationTarget: "final");
        var fixture = new EvaluationFixture("case", new("case", AlertSeverity.High, "orders", "failure"),
            AlertSeverity.Critical, ["Orders"], ["page"], false);
        var assessment = new AssessmentResult("a", "case", AlertSeverity.High,
            new(AlertSeverity.Critical, "Orders", "page", "reason", [], [], "team.orders", [], []),
            new(AlertSeverity.Critical, "Orders", "page", "reason", [], [], "team.orders", [], []),
            [], "p", "h", false, "model", null, null, null, 1, DateTimeOffset.UtcNow);

        var result = await new DeterministicRubricCriterionEvaluator().EvaluateAsync(
            new RubricEvaluationContext(fixture.Incident, assessment, fixture, criterion, "final"));

        Assert.True(result.Passed);
        Assert.Equal("Critical", result.ExpectedValue);
        Assert.Equal("Critical", result.ActualValue);
    }

    [Fact]
    public async Task Judge_invalid_score_is_an_evaluator_failure()
    {
        var client = new FakeClient("""{"criteria":[{"criterionId":"evidence","score":4,"explanation":"bad","evidence":[]}]}""");
        var criterion = new RubricCriterionDefinition("evidence", "Evidence", "Evidence", "llm_judge",
            "judge-v1", 3, 2, EvaluationTarget: "final");
        var fixture = new EvaluationFixture("case", new("case", AlertSeverity.High, "orders", "failure"),
            AlertSeverity.High, ["Orders"], ["page"], false);
        var context = new RubricEvaluationContext(fixture.Incident, null, fixture, criterion, "final");

        var result = await new LlmJudgeRubricCriterionEvaluator(client, "judge").EvaluateManyAsync([context]);

        Assert.Equal("evaluator_failure", result.Criteria[0].EvaluationStatus);
        Assert.Null(result.Criteria[0].Score);
        Assert.Null(result.TotalTokens);
    }

    [Fact]
    public async Task Judge_batch_accounts_for_tokens_once()
    {
        var client = new FakeClient(
            "{\"criteria\":[{\"criterionId\":\"one\",\"score\":2,\"explanation\":\"one\",\"evidence\":[]},{\"criterionId\":\"two\",\"score\":1,\"explanation\":\"two\",\"evidence\":[]}]}",
            10, 5, 15);
        var fixture = new EvaluationFixture("case", new("case", AlertSeverity.High, "orders", "failure"),
            AlertSeverity.High, ["Orders"], ["page"], false);
        var criteria = new[]
        {
            new RubricCriterionDefinition("one", "One", "One", "llm_judge", "judge-v1", 2, 1),
            new RubricCriterionDefinition("two", "Two", "Two", "llm_judge", "judge-v1", 2, 1)
        };
        var contexts = criteria.Select(x => new RubricEvaluationContext(
            fixture.Incident, null, fixture, x, "final")).ToArray();

        var result = await new LlmJudgeRubricCriterionEvaluator(client, "judge").EvaluateManyAsync(contexts);

        Assert.Equal(2, result.Criteria.Count);
        Assert.Equal(10, result.InputTokens);
        Assert.Equal(5, result.OutputTokens);
        Assert.Equal(15, result.TotalTokens);
        Assert.All(result.Criteria, x => Assert.Equal(result.JudgeEvaluationId, x.JudgeEvaluationId));
    }

    private sealed class FakeClient(string text, long? input = null, long? output = null, long? total = null) : IChatClient
    {
        public ChatClientMetadata Metadata => new("fake");
        public void Dispose() { }
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var response = new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { ModelId = "fake-judge" };
            if (input is not null)
                response.Usage = new UsageDetails
                {
                    InputTokenCount = input,
                    OutputTokenCount = output,
                    TotalTokenCount = total
                };
            return Task.FromResult(response);
        }

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, text);
            await Task.CompletedTask;
        }
    }
}
