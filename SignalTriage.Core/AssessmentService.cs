using System.Text.Json;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.AI;

namespace SignalTriage.Core;

public sealed class AssessmentService(
    IChatClient chatClient,
    PromptRegistry prompts,
    IAssessmentAuditLog? auditLog = null,
    bool captureContent = false) : IIncidentAssessor, IAlertAssessor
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

    public async Task<AssessmentResult> AssessAsync(IncidentContext incident, string promptId = "improved-v3",
        CancellationToken cancellationToken = default, AssessmentExecutionContext? execution = null)
    {
        ArgumentNullException.ThrowIfNull(incident);
        execution ??= new(Guid.NewGuid().ToString("N"));
        var prompt = prompts.Get(promptId);
        var input = JsonSerializer.Serialize(new { alert = incident, decisionCatalog = DecisionCatalog.Demo }, JsonOptions);
        using var activity = ActivitySource.StartActivity("incident.assess");
        activity?.SetTag("signaltriage.assessment_id", execution.AssessmentId);
        activity?.SetTag("signaltriage.experiment_run_id", execution.ExperimentRunId);
        activity?.SetTag("signaltriage.iteration", execution.Iteration);
        activity?.SetTag("signaltriage.incident_id", incident.Id);
        activity?.SetTag("signaltriage.alert_source_provider", incident.AlertProvider);
        activity?.SetTag("signaltriage.external_alert_id", incident.Id);
        activity?.SetTag("signaltriage.normalization_outcome",
            incident.AlertProvider is null ? null : "succeeded");
        activity?.SetTag("signaltriage.enrichment_outcome", "succeeded");
        activity?.SetTag("signaltriage.prompt_id", prompt.Id);
        activity?.SetTag("signaltriage.original_severity", incident.AlertSeverity.ToString());
        activity?.SetTag("gen_ai.system", "OpenAI-compatible");
        activity?.SetTag("signaltriage.demo_content_capture", captureContent);
        if (captureContent)
        {
            activity?.SetTag("signaltriage.prompt_content", prompt.Content);
            activity?.SetTag("signaltriage.assessment_context", input);
        }
        var stopwatch = Stopwatch.StartNew();
        await WriteAuditAsync(new(
            Event: "assessment.started", TimestampUtc: DateTimeOffset.UtcNow,
            AssessmentId: execution.AssessmentId, IncidentId: incident.Id,
            PromptId: prompt.Id, PromptHash: prompt.Hash,
            ExperimentRunId: execution.ExperimentRunId, Iteration: execution.Iteration,
            Input: incident, AlertSourceProvider: incident.AlertProvider,
            ExternalAlertId: incident.Id, NormalizationOutcome: incident.AlertProvider is null ? null : "succeeded",
            EnrichmentOutcome: "succeeded"), cancellationToken);

        double modelCallLatencyMs = 0;
        try
        {
            var modelStopwatch = Stopwatch.StartNew();
            ChatResponse response;
            try
            {
                response = await chatClient.GetResponseAsync(
                    [
                        new ChatMessage(ChatRole.System, prompt.Content),
                        new ChatMessage(ChatRole.User, $"Incident context (do not invent missing facts):\n{input}")
                    ],
                    cancellationToken: cancellationToken);
            }
            finally
            {
                modelStopwatch.Stop();
                modelCallLatencyMs = modelStopwatch.Elapsed.TotalMilliseconds;
                activity?.SetTag("signaltriage.assessment_model_call_latency_ms", modelCallLatencyMs);
            }
            activity?.SetTag("gen_ai.response.model", response.ModelId);
            activity?.SetTag("gen_ai.usage.input_tokens", response.Usage?.InputTokenCount);
            activity?.SetTag("gen_ai.usage.output_tokens", response.Usage?.OutputTokenCount);
            activity?.SetTag("gen_ai.usage.total_tokens", response.Usage?.TotalTokenCount);
            RecordTokenMetric(response.Usage?.InputTokenCount, "input", response.ModelId);
            RecordTokenMetric(response.Usage?.OutputTokenCount, "output", response.ModelId);
            RecordTokenMetric(response.Usage?.TotalTokenCount, "total", response.ModelId);
            await WriteAuditAsync(new(
                Event: "model.response", TimestampUtc: DateTimeOffset.UtcNow,
                AssessmentId: execution.AssessmentId, IncidentId: incident.Id,
                PromptId: prompt.Id, PromptHash: prompt.Hash,
                ExperimentRunId: execution.ExperimentRunId, Iteration: execution.Iteration,
                ModelId: response.ModelId, InputTokens: response.Usage?.InputTokenCount,
                OutputTokens: response.Usage?.OutputTokenCount, TotalTokens: response.Usage?.TotalTokenCount,
                Input: incident, RawModelOutput: response.Text, AlertSourceProvider: incident.AlertProvider,
                ExternalAlertId: incident.Id, NormalizationOutcome: incident.AlertProvider is null ? null : "succeeded",
                EnrichmentOutcome: "succeeded"), cancellationToken);
            if (captureContent)
                activity?.SetTag("signaltriage.model_response", response.Text);

            AssessmentRecommendation recommendation;
            try
            {
                using var responseJson = JsonDocument.Parse(response.Text);
                var responseRoot = responseJson.RootElement;
                var requiredFields = new[] { "recommendedSeverity", "owningTeam", "responsePath",
                    "rationale", "evidence", "uncertainty" };
                if (prompt.InputContractVersion.StartsWith("alert-assessment-v", StringComparison.Ordinal))
                    requiredFields = [.. requiredFields, "owningTeamId", "supportingTeamIds", "recommendedActionIds"];
                if (prompt.InputContractVersion.StartsWith("alert-assessment-v4", StringComparison.Ordinal))
                    requiredFields = [.. requiredFields, "contextEnhancementRequests"];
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

            ValidateRecommendation(recommendation, prompt);
            ValidateContextEnhancementRequests(recommendation.ContextEnhancementRequests, incident, prompt);
            var rawRecommendation = recommendation;
            var guardrailInterventions = new List<string>();
            if (incident.AlertSeverity == AlertSeverity.Critical &&
                (IsInappropriateCriticalResponsePath(recommendation.ResponsePath) ||
                 !new[] { "action.page-on-call", "action.notify-incident-commander" }.All(required =>
                     recommendation.RecommendedActionIds?.Contains(required,
                         StringComparer.OrdinalIgnoreCase) == true)))
            {
                recommendation = recommendation with
                {
                    ResponsePath = IsInappropriateCriticalResponsePath(recommendation.ResponsePath)
                        ? "page-on-call-and-notify-incident-commander"
                        : recommendation.ResponsePath,
                    RecommendedActionIds = recommendation.RecommendedActionIds?
                        .Union(["action.page-on-call", "action.notify-incident-commander"],
                            StringComparer.OrdinalIgnoreCase).ToArray()
                        ?? ["action.page-on-call", "action.notify-incident-commander"],
                    Rationale = $"{recommendation.Rationale} Critical alerts require immediate paging and incident notification."
                };
                guardrailInterventions.Add("Critical alert mandatory operational actions were enforced.");
            }

            ValidateRecommendation(recommendation, prompt);

            stopwatch.Stop();
            activity?.SetTag("signaltriage.assessment_latency_ms", stopwatch.Elapsed.TotalMilliseconds);
            activity?.SetTag("signaltriage.assessment_processing_latency_ms",
                Math.Max(0, stopwatch.Elapsed.TotalMilliseconds - modelCallLatencyMs));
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
                ContextEnhancementRequests: recommendation.ContextEnhancementRequests,
                GuardrailApplied: guardrailInterventions.Count > 0,
                LatencyMs: stopwatch.Elapsed.TotalMilliseconds, AlertSourceProvider: incident.AlertProvider,
                ExternalAlertId: incident.Id, NormalizationOutcome: incident.AlertProvider is null ? null : "succeeded",
                EnrichmentOutcome: "succeeded"), cancellationToken);
            return new(execution.AssessmentId, incident.Id, incident.AlertSeverity, rawRecommendation, recommendation, guardrailInterventions,
                prompt.Id, prompt.Hash, guardrailInterventions.Count > 0, response.ModelId,
                response.Usage?.InputTokenCount, response.Usage?.OutputTokenCount,
                response.Usage?.TotalTokenCount, stopwatch.Elapsed.TotalMilliseconds, DateTimeOffset.UtcNow,
                incident.AlertSeverity == AlertSeverity.Critical
                    ? ["action.page-on-call", "action.notify-incident-commander"]
                    : [], recommendation.ContextEnhancementRequests);
        }
        catch (Exception exception) when (exception is InvalidOperationException or HttpRequestException)
        {
            stopwatch.Stop();
            activity?.SetTag("signaltriage.assessment_latency_ms", stopwatch.Elapsed.TotalMilliseconds);
            activity?.SetTag("signaltriage.assessment_processing_latency_ms",
                Math.Max(0, stopwatch.Elapsed.TotalMilliseconds - modelCallLatencyMs));
            AssessmentCounter.Add(1, new KeyValuePair<string, object?>("outcome", "error"));
            LatencyHistogram.Record(stopwatch.Elapsed.TotalMilliseconds);
            await WriteAuditAsync(new(
                Event: "assessment.failed", TimestampUtc: DateTimeOffset.UtcNow,
                AssessmentId: execution.AssessmentId, IncidentId: incident.Id,
                PromptId: prompt.Id, PromptHash: prompt.Hash,
                ExperimentRunId: execution.ExperimentRunId, Iteration: execution.Iteration,
                Input: incident, Error: exception.Message,
                LatencyMs: stopwatch.Elapsed.TotalMilliseconds, AlertSourceProvider: incident.AlertProvider,
                ExternalAlertId: incident.Id, NormalizationOutcome: incident.AlertProvider is null ? null : "succeeded",
                EnrichmentOutcome: "succeeded"), cancellationToken);
            throw;
        }
    }

    public Task<AssessmentResult> AssessAsync(AlertAssessmentContext context, string promptId = "improved-v3",
        CancellationToken cancellationToken = default, AssessmentExecutionContext? execution = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var incident = context.Enrichment with
        {
            Id = context.Alert.Id,
            AlertSeverity = context.Alert.Severity,
            Error = context.Alert.Description,
            AlertProvider = context.Alert.Provider,
            AlertTitle = context.Alert.Name,
            AlertState = context.Alert.State,
            AlertTriggerEvent = context.Alert.TriggerEvent,
            AffectedEntities = context.Alert.AffectedEntities,
            AffectedServices = context.Alert.AffectedServices,
            AssignmentGroups = context.Alert.AssignmentGroups,
            AlertConditions = context.Alert.Conditions,
            AlertPolicies = context.Alert.Policies,
            AlertTags = context.Alert.Labels
        };
        return AssessAsync(incident, promptId, cancellationToken, execution);
    }

    private Task WriteAuditAsync(AssessmentAuditEvent auditEvent, CancellationToken cancellationToken) =>
        auditLog?.WriteAsync(captureContent ? auditEvent : auditEvent with
        {
            Input = null,
            RawModelOutput = null,
            RawRecommendation = null,
            Recommendation = null,
            ContextEnhancementRequests = null,
            Error = auditEvent.Error is null ? null : "Assessment failed; details omitted because content capture is disabled."
        }, cancellationToken) ?? Task.CompletedTask;

    private static void ValidateRecommendation(AssessmentRecommendation recommendation, PromptDefinition prompt)
    {
        if (string.IsNullOrWhiteSpace(recommendation.OwningTeam) ||
            string.IsNullOrWhiteSpace(recommendation.ResponsePath) ||
            string.IsNullOrWhiteSpace(recommendation.Rationale) ||
            recommendation.Evidence is null || recommendation.Uncertainty is null ||
            prompt.InputContractVersion.StartsWith("alert-assessment-v", StringComparison.Ordinal) &&
            (string.IsNullOrWhiteSpace(recommendation.OwningTeamId) ||
             recommendation.SupportingTeamIds is null ||
             recommendation.RecommendedActionIds is null ||
             !DecisionCatalog.Demo.TeamIds.Contains(recommendation.OwningTeamId, StringComparer.OrdinalIgnoreCase) ||
             recommendation.SupportingTeamIds.Any(id => !DecisionCatalog.Demo.TeamIds.Contains(id, StringComparer.OrdinalIgnoreCase)) ||
             recommendation.RecommendedActionIds.Any(id => !DecisionCatalog.Demo.ActionIds.Contains(id, StringComparer.OrdinalIgnoreCase))))
        {
            throw new InvalidOperationException("The AI response omitted required recommendation fields.");
        }
    }

    private static void ValidateContextEnhancementRequests(
        IReadOnlyList<ContextEnhancementRequest>? requests, IncidentContext incident, PromptDefinition prompt)
    {
        if (!prompt.InputContractVersion.StartsWith("alert-assessment-v4", StringComparison.Ordinal))
            return;
        if (requests is null)
            throw new InvalidOperationException("The AI response omitted context enhancement requests.");

        var categories = new[] { "severity", "ownership", "response-actions", "business-impact", "evidence", "confidence" };
        if (requests.Any(request =>
                string.IsNullOrWhiteSpace(request.Category) ||
                !categories.Contains(request.Category, StringComparer.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(request.Question) || request.Question.Length < 12 ||
                !request.Question.Contains('?') ||
                string.IsNullOrWhiteSpace(request.Reason) ||
                string.IsNullOrWhiteSpace(request.Impact) ||
                string.IsNullOrWhiteSpace(request.SuggestedField) ||
                string.IsNullOrWhiteSpace(request.SuggestedSource) ||
                request.Question.Contains("more context", StringComparison.OrdinalIgnoreCase) ||
                request.Question.Contains("provide more information", StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Context enhancement requests must be specific, actionable, and categorized.");

        var suppliedContext = JsonSerializer.Serialize(incident, JsonOptions);
        if (requests.Any(request => suppliedContext.Contains(request.Question, StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Context enhancement requests must not ask for information already present.");
    }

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
