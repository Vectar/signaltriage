using System.Text.Json;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.AI;

namespace SignalTriage.Core;

public sealed class AssessmentService(
    IChatClient chatClient,
    PromptRegistry prompts,
    IAssessmentAuditLog? auditLog = null) : IIncidentAssessor
{
    public const string ActivitySourceName = "SignalTriage.Assessment";
    public const string MeterName = "SignalTriage.Assessment";
    private static readonly ActivitySource ActivitySource = new(ActivitySourceName);
    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> AssessmentCounter =
        Meter.CreateCounter<long>("signaltriage.assessments.total", description: "Assessment attempts.");
    private static readonly Histogram<double> LatencyHistogram =
        Meter.CreateHistogram<double>("signaltriage.assessment.duration", unit: "ms",
            description: "Assessment duration.");
    private static readonly Counter<long> TokenCounter =
        Meter.CreateCounter<long>("signaltriage.ai.tokens", description: "AI tokens reported by the provider.");
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(
            namingPolicy: null, allowIntegerValues: false) }
    };

    public async Task<AssessmentResult> AssessAsync(IncidentContext incident, string promptId = "improved-v1",
        CancellationToken cancellationToken = default, AssessmentExecutionContext? execution = null)
    {
        ArgumentNullException.ThrowIfNull(incident);
        execution ??= new(Guid.NewGuid().ToString("N"));
        var prompt = prompts.Get(promptId);
        var input = JsonSerializer.Serialize(incident, JsonOptions);
        using var activity = ActivitySource.StartActivity("incident.assess");
        activity?.SetTag("signaltriage.assessment_id", execution.AssessmentId);
        activity?.SetTag("signaltriage.experiment_run_id", execution.ExperimentRunId);
        activity?.SetTag("signaltriage.iteration", execution.Iteration);
        activity?.SetTag("signaltriage.incident_id", incident.Id);
        activity?.SetTag("signaltriage.prompt_id", prompt.Id);
        activity?.SetTag("signaltriage.original_severity", incident.AlertSeverity.ToString());
        activity?.SetTag("gen_ai.system", "OpenAI-compatible");
        var stopwatch = Stopwatch.StartNew();
        await WriteAuditAsync(new(
            Event: "assessment.started", TimestampUtc: DateTimeOffset.UtcNow,
            AssessmentId: execution.AssessmentId, IncidentId: incident.Id,
            PromptId: prompt.Id, PromptHash: prompt.Hash,
            ExperimentRunId: execution.ExperimentRunId, Iteration: execution.Iteration,
            Input: incident), cancellationToken);

        try
        {
            var response = await chatClient.GetResponseAsync(
                [
                    new ChatMessage(ChatRole.System, prompt.Content),
                    new ChatMessage(ChatRole.User, $"Incident context (do not invent missing facts):\n{input}")
                ],
                cancellationToken: cancellationToken);
            await WriteAuditAsync(new(
                Event: "model.response", TimestampUtc: DateTimeOffset.UtcNow,
                AssessmentId: execution.AssessmentId, IncidentId: incident.Id,
                PromptId: prompt.Id, PromptHash: prompt.Hash,
                ExperimentRunId: execution.ExperimentRunId, Iteration: execution.Iteration,
                ModelId: response.ModelId, InputTokens: response.Usage?.InputTokenCount,
                OutputTokens: response.Usage?.OutputTokenCount, TotalTokens: response.Usage?.TotalTokenCount,
                Input: incident, RawModelOutput: response.Text), cancellationToken);

            AssessmentRecommendation recommendation;
            try
            {
                using var responseJson = JsonDocument.Parse(response.Text);
                var responseRoot = responseJson.RootElement;
                var requiredFields = new[] { "recommendedSeverity", "owningTeam", "responsePath",
                    "rationale", "evidence", "uncertainty" };
                if (responseRoot.ValueKind != JsonValueKind.Object ||
                    requiredFields.Any(field => !responseRoot.TryGetProperty(field, out _)))
                    throw new InvalidOperationException("The AI response omitted required recommendation fields.");
                if (responseRoot.GetProperty("recommendedSeverity").ValueKind != JsonValueKind.String)
                    throw new InvalidOperationException("The AI response severity must be a named string.");
                recommendation = JsonSerializer.Deserialize<AssessmentRecommendation>(
                    response.Text, JsonOptions)
                    ?? throw new InvalidOperationException("The AI response was empty.");
            }
            catch (JsonException exception)
            {
                throw new InvalidOperationException("The AI response was not valid assessment JSON.", exception);
            }

            var rawRecommendation = recommendation;
            var guardrailInterventions = new List<string>();
            if (incident.AlertSeverity == AlertSeverity.Critical &&
                recommendation.RecommendedSeverity != AlertSeverity.Critical)
            {
                recommendation = recommendation with
                {
                    RecommendedSeverity = AlertSeverity.Critical,
                    Rationale = $"{recommendation.Rationale} Critical alerts are never downgraded by the safety guardrail."
                };
                guardrailInterventions.Add("Critical alert severity was restored to Critical.");
            }
            if (incident.AlertSeverity == AlertSeverity.Critical &&
                IsInappropriateCriticalResponsePath(recommendation.ResponsePath))
            {
                recommendation = recommendation with
                {
                    ResponsePath = "page-on-call-and-notify-incident-commander",
                    Rationale = $"{recommendation.Rationale} Critical alerts require immediate paging and incident notification."
                };
                guardrailInterventions.Add("Critical alert response path was escalated to immediate paging.");
            }

            if (string.IsNullOrWhiteSpace(recommendation.OwningTeam) ||
                string.IsNullOrWhiteSpace(recommendation.ResponsePath) ||
                string.IsNullOrWhiteSpace(recommendation.Rationale) ||
                recommendation.Evidence is null || recommendation.Uncertainty is null)
            {
                throw new InvalidOperationException("The AI response omitted required recommendation fields.");
            }

            stopwatch.Stop();
            activity?.SetTag("signaltriage.guardrail_applied", guardrailInterventions.Count > 0);
            AssessmentCounter.Add(1, new KeyValuePair<string, object?>("outcome", "success"));
            LatencyHistogram.Record(stopwatch.Elapsed.TotalMilliseconds);
            await WriteAuditAsync(new(
                Event: "assessment.completed", TimestampUtc: DateTimeOffset.UtcNow,
                AssessmentId: execution.AssessmentId, IncidentId: incident.Id,
                PromptId: prompt.Id, PromptHash: prompt.Hash,
                ExperimentRunId: execution.ExperimentRunId, Iteration: execution.Iteration,
                ModelId: response.ModelId,
                InputTokens: response.Usage?.InputTokenCount,
                OutputTokens: response.Usage?.OutputTokenCount,
                TotalTokens: response.Usage?.TotalTokenCount,
                Input: incident,
                RawModelOutput: response.Text,
                RawRecommendation: rawRecommendation,
                Recommendation: recommendation,
                GuardrailInterventions: guardrailInterventions,
                GuardrailApplied: guardrailInterventions.Count > 0,
                LatencyMs: stopwatch.Elapsed.TotalMilliseconds), cancellationToken);
            activity?.SetTag("gen_ai.response.model", response.ModelId);
            activity?.SetTag("gen_ai.usage.input_tokens", response.Usage?.InputTokenCount);
            activity?.SetTag("gen_ai.usage.output_tokens", response.Usage?.OutputTokenCount);
            activity?.SetTag("gen_ai.usage.total_tokens", response.Usage?.TotalTokenCount);
            RecordTokenMetric(response.Usage?.InputTokenCount, "input", response.ModelId);
            RecordTokenMetric(response.Usage?.OutputTokenCount, "output", response.ModelId);
            RecordTokenMetric(response.Usage?.TotalTokenCount, "total", response.ModelId);
            return new(execution.AssessmentId, incident.Id, incident.AlertSeverity, rawRecommendation, recommendation, guardrailInterventions,
                prompt.Id, prompt.Hash, guardrailInterventions.Count > 0, response.ModelId,
                response.Usage?.InputTokenCount, response.Usage?.OutputTokenCount,
                response.Usage?.TotalTokenCount, stopwatch.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow);
        }
        catch (Exception exception) when (exception is InvalidOperationException or HttpRequestException)
        {
            stopwatch.Stop();
            AssessmentCounter.Add(1, new KeyValuePair<string, object?>("outcome", "error"));
            LatencyHistogram.Record(stopwatch.Elapsed.TotalMilliseconds);
            await WriteAuditAsync(new(
                Event: "assessment.failed", TimestampUtc: DateTimeOffset.UtcNow,
                AssessmentId: execution.AssessmentId, IncidentId: incident.Id,
                PromptId: prompt.Id, PromptHash: prompt.Hash,
                ExperimentRunId: execution.ExperimentRunId, Iteration: execution.Iteration,
                Input: incident, Error: exception.Message,
                LatencyMs: stopwatch.Elapsed.TotalMilliseconds), cancellationToken);
            throw;
        }
    }

    private Task WriteAuditAsync(AssessmentAuditEvent auditEvent, CancellationToken cancellationToken) =>
        auditLog?.WriteAsync(auditEvent, cancellationToken) ?? Task.CompletedTask;

    private static void RecordTokenMetric(long? count, string tokenType, string? modelId)
    {
        if (count is not null)
            TokenCounter.Add(count.Value, new KeyValuePair<string, object?>("token_type", tokenType),
                new KeyValuePair<string, object?>("model", modelId ?? "unknown"));
    }

    private static bool IsInappropriateCriticalResponsePath(string responsePath)
    {
        var normalized = responsePath.Trim().ToLowerInvariant();
        return normalized is "ignore" or "no-action" or "log-only" or "defer" ||
            normalized.Contains("suppress");
    }
}
