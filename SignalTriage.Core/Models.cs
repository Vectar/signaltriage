using System.ComponentModel.DataAnnotations;

namespace SignalTriage.Core;

public enum AlertSeverity { Low, Medium, High, Critical }

public sealed record IncidentContext(
    [property: Required] string Id,
    AlertSeverity AlertSeverity,
    [property: Required] string Service,
    [property: Required] string Error,
    IReadOnlyList<string>? HistoryAndResolutions = null,
    IReadOnlyList<string>? RecentDeployments = null,
    IReadOnlyList<string>? Dependencies = null,
    string? BusinessCustomerImpact = null,
    string? RelevantCodeExcerpt = null,
    string? AlertProvider = null,
    string? AlertTitle = null,
    string? AlertState = null,
    string? AlertTriggerEvent = null,
    IReadOnlyList<string>? AffectedEntities = null,
    IReadOnlyList<string>? AffectedServices = null,
    IReadOnlyList<string>? AssignmentGroups = null,
    IReadOnlyList<string>? AlertConditions = null,
    IReadOnlyList<string>? AlertPolicies = null,
    IReadOnlyDictionary<string, string>? AlertTags = null,
    string? Environment = null,
    IReadOnlyDictionary<string, string>? DependencyHealth = null);

public sealed record AssessmentRecommendation(
    AlertSeverity RecommendedSeverity,
    string OwningTeam,
    string ResponsePath,
    string Rationale,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> Uncertainty,
    string? OwningTeamId = null,
    IReadOnlyList<string>? SupportingTeamIds = null,
    IReadOnlyList<string>? RecommendedActionIds = null,
    IReadOnlyList<ContextEnhancementRequest>? ContextEnhancementRequests = null);

public sealed record ContextEnhancementRequest(
    string Category,
    string Question,
    string Reason,
    string Impact,
    string SuggestedField,
    string SuggestedSource);

public sealed record DecisionCatalog(
    IReadOnlyList<string> TeamIds,
    IReadOnlyList<string> ActionIds)
{
    public static DecisionCatalog Demo { get; } = new(
        ["team.checkout", "team.payments", "team.catalog", "team.search", "team.platform",
         "team.orders", "team.database", "team.identity", "team.security", "team.fulfillment"],
        ["action.monitor", "action.ticket", "action.page-on-call",
         "action.rollback", "action.notify-incident-commander"]);
}

public sealed record AssessmentResult(
    string AssessmentId,
    string IncidentId,
    AlertSeverity OriginalAlertSeverity,
    AssessmentRecommendation RawRecommendation,
    AssessmentRecommendation Recommendation,
    IReadOnlyList<string> GuardrailInterventions,
    string PromptId,
    string PromptHash,
    bool GuardrailApplied,
    string? ModelId,
    long? InputTokens,
    long? OutputTokens,
    long? TotalTokens,
    double LatencyMs,
    DateTimeOffset CreatedAtUtc,
    IReadOnlyList<string>? MandatoryOperationalActionIds = null,
    IReadOnlyList<ContextEnhancementRequest>? ContextEnhancementRequests = null);

public sealed record AssessmentExecutionContext(
    string AssessmentId,
    string? ExperimentRunId = null,
    int? Iteration = null);

public sealed record AlertAssessmentContext(
    NormalizedAlert Alert,
    IncidentContext Enrichment);

public interface IIncidentAssessor
{
    Task<AssessmentResult> AssessAsync(IncidentContext incident, string promptId = "improved-v3",
        CancellationToken cancellationToken = default, AssessmentExecutionContext? execution = null);
}

public interface IAlertAssessor
{
    Task<AssessmentResult> AssessAsync(AlertAssessmentContext context, string promptId = "improved-v3",
        CancellationToken cancellationToken = default, AssessmentExecutionContext? execution = null);
}
