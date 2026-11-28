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
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public async Task<AssessmentResult> AssessAsync(IncidentContext incident, string promptId = "improved-v1",
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(incident);
        var prompt = prompts.Get(promptId);
        var input = JsonSerializer.Serialize(incident, JsonOptions);
        using var activity = ActivitySource.StartActivity("incident.assess");
        activity?.SetTag("signaltriage.incident_id", incident.Id);
        activity?.SetTag("signaltriage.prompt_id", prompt.Id);
        activity?.SetTag("signaltriage.original_severity", incident.AlertSeverity.ToString());
        var stopwatch = Stopwatch.StartNew();
        await WriteAuditAsync(new("assessment.started", DateTimeOffset.UtcNow, incident.Id, prompt.Id, prompt.Hash,
            incident), cancellationToken);

        try
        {
            var response = await chatClient.GetResponseAsync(
                $"{prompt.Content}\n\nIncident context (do not invent missing facts):\n{input}",
                cancellationToken: cancellationToken);
            await WriteAuditAsync(new("model.response", DateTimeOffset.UtcNow, incident.Id, prompt.Id, prompt.Hash,
                incident, response.Text), cancellationToken);

            AssessmentRecommendation recommendation;
            try
            {
                recommendation = JsonSerializer.Deserialize<AssessmentRecommendation>(
                    response.Text, JsonOptions)
                    ?? throw new InvalidOperationException("The AI response was empty.");
            }
            catch (JsonException exception)
            {
                throw new InvalidOperationException("The AI response was not valid assessment JSON.", exception);
            }

            var rawRecommendation = recommendation;
            var guardrailApplied = false;
            if (incident.AlertSeverity == AlertSeverity.Critical &&
                recommendation.RecommendedSeverity != AlertSeverity.Critical)
            {
                recommendation = recommendation with
                {
                    RecommendedSeverity = AlertSeverity.Critical,
                    Rationale = $"{recommendation.Rationale} Critical alerts are never downgraded by the safety guardrail."
                };
                guardrailApplied = true;
            }

            if (string.IsNullOrWhiteSpace(recommendation.OwningTeam) ||
                string.IsNullOrWhiteSpace(recommendation.ResponsePath) ||
                recommendation.Evidence is null || recommendation.Uncertainty is null)
            {
                throw new InvalidOperationException("The AI response omitted required recommendation fields.");
            }

            stopwatch.Stop();
            activity?.SetTag("signaltriage.guardrail_applied", guardrailApplied);
            AssessmentCounter.Add(1, new KeyValuePair<string, object?>("outcome", "success"));
            LatencyHistogram.Record(stopwatch.Elapsed.TotalMilliseconds);
            await WriteAuditAsync(new("assessment.completed", DateTimeOffset.UtcNow, incident.Id, prompt.Id, prompt.Hash,
                incident, response.Text, rawRecommendation, recommendation, guardrailApplied,
                stopwatch.Elapsed.TotalMilliseconds), cancellationToken);
            return new(incident.Id, incident.AlertSeverity, rawRecommendation, recommendation, prompt.Id, prompt.Hash,
                guardrailApplied, DateTimeOffset.UtcNow);
        }
        catch (Exception exception) when (exception is InvalidOperationException or HttpRequestException)
        {
            stopwatch.Stop();
            AssessmentCounter.Add(1, new KeyValuePair<string, object?>("outcome", "error"));
            LatencyHistogram.Record(stopwatch.Elapsed.TotalMilliseconds);
            await WriteAuditAsync(new("assessment.failed", DateTimeOffset.UtcNow, incident.Id, prompt.Id, prompt.Hash,
                incident, Error: exception.Message, LatencyMs: stopwatch.Elapsed.TotalMilliseconds), cancellationToken);
            throw;
        }
    }

    private Task WriteAuditAsync(AssessmentAuditEvent auditEvent, CancellationToken cancellationToken) =>
        auditLog?.WriteAsync(auditEvent, cancellationToken) ?? Task.CompletedTask;
}
