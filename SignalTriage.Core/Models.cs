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
    string? RelevantCodeExcerpt = null);

public sealed record AssessmentRecommendation(
    AlertSeverity RecommendedSeverity,
    string OwningTeam,
    string ResponsePath,
    string Rationale,
    IReadOnlyList<string> Evidence,
    IReadOnlyList<string> Uncertainty);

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
    DateTimeOffset CreatedAtUtc);

public sealed record AssessmentExecutionContext(
    string AssessmentId,
    string? ExperimentRunId = null,
    int? Iteration = null);

public interface IIncidentAssessor
{
    Task<AssessmentResult> AssessAsync(IncidentContext incident, string promptId = "improved-v1",
        CancellationToken cancellationToken = default, AssessmentExecutionContext? execution = null);
}
