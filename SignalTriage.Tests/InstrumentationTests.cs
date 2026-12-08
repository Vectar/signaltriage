using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;
using OpenTelemetry;
using OpenTelemetry.Trace;
using SignalTriage.Core;
using SignalTriage.Runner;

namespace SignalTriage.Tests;

public sealed class InstrumentationTests
{
    private const string ValidResponse = """{"recommendedSeverity":"High","owningTeam":"Search","owningTeamId":"team.search","supportingTeamIds":[],"recommendedActionIds":["action.monitor"],"responsePath":"monitor","rationale":"reason","evidence":["error"],"uncertainty":[]}""";

    [Fact]
    public async Task Runner_exports_assessment_with_parent_identifiers_usage_and_separate_timings()
    {
        var exported = new ConcurrentQueue<Activity>();
        using var provider = RunnerTelemetry.Configure(Sdk.CreateTracerProviderBuilder())
            .AddProcessor(new SimpleActivityExportProcessor(new RecordingExporter(exported)))
            .Build();
        using var source = new ActivitySource("SignalTriage.Experiment");
        var id = Guid.NewGuid().ToString("N");
        ActivityTraceId traceId;
        ActivitySpanId parentId;
        var audit = new RecordingAudit();
        using (var parent = source.StartActivity("experiment.assessment"))
        {
            Assert.NotNull(parent);
            traceId = parent.TraceId;
            parentId = parent.SpanId;
            parent.SetTag("signaltriage.experiment_run_id", "run-1");
            await new AssessmentService(new FakeClient(ValidResponse), new PromptRegistry(), audit)
                .AssessAsync(new IncidentContext("incident", AlertSeverity.High, "search", "private context"),
                    "improved-v3", execution: new AssessmentExecutionContext(id, "run-1", 3));
        }

        var span = Assert.Single(exported, activity =>
            activity.OperationName == "incident.assess" && Equals(activity.GetTagItem("signaltriage.assessment_id"), id));
        Assert.Equal(traceId, span.TraceId);
        Assert.Equal(parentId, span.ParentSpanId);
        Assert.Contains(exported, activity => activity.OperationName == "experiment.assessment" &&
            activity.SpanId == parentId && Equals(activity.GetTagItem("signaltriage.experiment_run_id"), "run-1"));
        Assert.Equal("run-1", span.GetTagItem("signaltriage.experiment_run_id"));
        Assert.Equal(3, span.GetTagItem("signaltriage.iteration"));
        Assert.Equal("improved-v3", span.GetTagItem("signaltriage.prompt_id"));
        Assert.Equal(12L, span.GetTagItem("gen_ai.usage.input_tokens"));
        Assert.Equal(7L, span.GetTagItem("gen_ai.usage.output_tokens"));
        Assert.Equal(19L, span.GetTagItem("gen_ai.usage.total_tokens"));
        var modelDuration = Assert.IsType<double>(span.GetTagItem("signaltriage.assessment_model_call_latency_ms"));
        var assessmentDuration = Assert.IsType<double>(span.GetTagItem("signaltriage.assessment_latency_ms"));
        var processingDuration = Assert.IsType<double>(span.GetTagItem("signaltriage.assessment_processing_latency_ms"));
        Assert.True(modelDuration > 0);
        Assert.True(assessmentDuration >= modelDuration);
        Assert.InRange(Math.Abs(assessmentDuration - modelDuration - processingDuration), 0, 0.001);
        Assert.False((bool)span.GetTagItem("signaltriage.demo_content_capture")!);
        Assert.Null(span.GetTagItem("signaltriage.prompt_content"));
        Assert.Null(span.GetTagItem("signaltriage.assessment_context"));
        Assert.Null(span.GetTagItem("signaltriage.model_response"));
        Assert.All(audit.Events, item =>
        {
            Assert.Null(item.Input);
            Assert.Null(item.RawModelOutput);
            Assert.Null(item.RawRecommendation);
            Assert.Null(item.Recommendation);
        });
    }

    [Fact]
    public async Task Missing_provider_usage_remains_missing_and_opted_in_audit_keeps_response()
    {
        var exported = new ConcurrentQueue<Activity>();
        using var provider = RunnerTelemetry.Configure(Sdk.CreateTracerProviderBuilder())
            .AddProcessor(new SimpleActivityExportProcessor(new RecordingExporter(exported)))
            .Build();
        var audit = new RecordingAudit();
        var id = Guid.NewGuid().ToString("N");
        var result = await new AssessmentService(new FakeClient(ValidResponse, includeUsage: false),
                new PromptRegistry(), audit, captureContent: true)
            .AssessAsync(new IncidentContext("incident", AlertSeverity.High, "search", "private context"),
                "improved-v3", execution: new AssessmentExecutionContext(id));

        var span = Assert.Single(exported, activity =>
            activity.OperationName == "incident.assess" && Equals(activity.GetTagItem("signaltriage.assessment_id"), id));
        Assert.Null(span.GetTagItem("gen_ai.usage.input_tokens"));
        Assert.Null(result.InputTokens);
        var completed = Assert.Single(audit.Events, item => item.Event == "assessment.completed");
        Assert.Equal(ValidResponse, completed.RawModelOutput);
        Assert.NotNull(completed.Input);
        Assert.NotNull(completed.RawRecommendation);
        Assert.NotNull(completed.Recommendation);
    }

    [Fact]
    public async Task Failed_model_call_still_records_model_and_assessment_durations()
    {
        var exported = new ConcurrentQueue<Activity>();
        using var provider = RunnerTelemetry.Configure(Sdk.CreateTracerProviderBuilder())
            .AddProcessor(new SimpleActivityExportProcessor(new RecordingExporter(exported)))
            .Build();
        var id = Guid.NewGuid().ToString("N");
        await Assert.ThrowsAsync<HttpRequestException>(() =>
            new AssessmentService(new FakeClient(ValidResponse, fail: true), new PromptRegistry())
                .AssessAsync(new IncidentContext("incident", AlertSeverity.High, "search", "private context"),
                    "improved-v3", execution: new AssessmentExecutionContext(id)));
        var span = Assert.Single(exported, activity =>
            activity.OperationName == "incident.assess" && Equals(activity.GetTagItem("signaltriage.assessment_id"), id));
        Assert.IsType<double>(span.GetTagItem("signaltriage.assessment_model_call_latency_ms"));
        Assert.IsType<double>(span.GetTagItem("signaltriage.assessment_latency_ms"));
        Assert.IsType<double>(span.GetTagItem("signaltriage.assessment_processing_latency_ms"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Invalid_response_keeps_usage_and_content_capture_is_opt_in(bool captureContent)
    {
        var exported = new ConcurrentQueue<Activity>();
        using var provider = RunnerTelemetry.Configure(Sdk.CreateTracerProviderBuilder())
            .AddProcessor(new SimpleActivityExportProcessor(new RecordingExporter(exported)))
            .Build();
        var audit = new RecordingAudit();
        var id = Guid.NewGuid().ToString("N");
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new AssessmentService(new FakeClient("private invalid response"), new PromptRegistry(), audit, captureContent)
                .AssessAsync(new IncidentContext("incident", AlertSeverity.High, "search", "private context"),
                    "improved-v3", execution: new AssessmentExecutionContext(id, "run-2", 4)));

        var span = Assert.Single(exported, activity =>
            activity.OperationName == "incident.assess" && Equals(activity.GetTagItem("signaltriage.assessment_id"), id));
        Assert.Equal(12L, span.GetTagItem("gen_ai.usage.input_tokens"));
        Assert.Equal(7L, span.GetTagItem("gen_ai.usage.output_tokens"));
        Assert.IsType<double>(span.GetTagItem("signaltriage.assessment_model_call_latency_ms"));
        Assert.IsType<double>(span.GetTagItem("signaltriage.assessment_latency_ms"));
        Assert.IsType<double>(span.GetTagItem("signaltriage.assessment_processing_latency_ms"));
        Assert.Equal(captureContent, span.GetTagItem("signaltriage.demo_content_capture"));
        Assert.Equal(captureContent, span.GetTagItem("signaltriage.prompt_content") is not null);
        Assert.Equal(captureContent, span.GetTagItem("signaltriage.assessment_context") is not null);
        Assert.Equal(captureContent, span.GetTagItem("signaltriage.model_response") is not null);
        var responseEvent = Assert.Single(audit.Events, item => item.Event == "model.response");
        Assert.Equal(captureContent, responseEvent.Input is not null);
        Assert.Equal(captureContent, responseEvent.RawModelOutput is not null);
        Assert.Equal(12L, responseEvent.InputTokens);
        Assert.Contains(audit.Events, item => item.Event == "assessment.failed" && item.Error is not null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Webhook_audit_content_is_opt_in(bool captureContent)
    {
        var path = Path.GetTempFileName();
        try
        {
            var alert = new NormalizedAlert("id", "provider", "name", AlertSeverity.High, "service", "private context");
            await new JsonlWebhookAuditLog(path, captureContent).WriteAsync(
                new WebhookAuditEvent("alert.rejected", DateTimeOffset.UtcNow, "provider", "id",
                    "private payload", alert, "private error"));
            using var json = JsonDocument.Parse(await File.ReadAllTextAsync(path));
            Assert.Equal(captureContent, json.RootElement.GetProperty("rawPayload").ValueKind == JsonValueKind.String);
            Assert.Equal(captureContent, json.RootElement.GetProperty("normalizedAlert").ValueKind == JsonValueKind.Object);
            Assert.Equal(captureContent, json.RootElement.GetProperty("error").GetString() == "private error");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private sealed class RecordingExporter(ConcurrentQueue<Activity> exported) : BaseExporter<Activity>
    {
        public override ExportResult Export(in Batch<Activity> batch)
        {
            foreach (var activity in batch)
                exported.Enqueue(activity);
            return ExportResult.Success;
        }
    }

    private sealed class RecordingAudit : IAssessmentAuditLog
    {
        public List<AssessmentAuditEvent> Events { get; } = [];
        public Task WriteAsync(AssessmentAuditEvent auditEvent, CancellationToken cancellationToken = default)
        {
            Events.Add(auditEvent);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeClient(string text, bool includeUsage = true, bool fail = false) : IChatClient
    {
        public ChatClientMetadata Metadata => new("fake");
        public void Dispose() { }
        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            fail ? Task.FromException<ChatResponse>(new HttpRequestException("model call failed")) :
            Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, text))
            {
                ModelId = "fake-model",
                Usage = includeUsage ? new UsageDetails { InputTokenCount = 12, OutputTokenCount = 7, TotalTokenCount = 19 } : null
            });

        public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages, ChatOptions? options = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            yield return new ChatResponseUpdate(ChatRole.Assistant, text);
            await Task.CompletedTask;
        }
    }
}
