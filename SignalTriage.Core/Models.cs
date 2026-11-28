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
    string IncidentId,
    AlertSeverity OriginalAlertSeverity,
    AssessmentRecommendation RawRecommendation,
    AssessmentRecommendation Recommendation,
    string PromptId,
    string PromptHash,
    bool GuardrailApplied,
    DateTimeOffset CreatedAtUtc);

public sealed record PromptDefinition(string Id, string Content)
{
    public string Hash => Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Content)))[..16];
}

public interface IIncidentAssessor
{
    Task<AssessmentResult> AssessAsync(IncidentContext incident, string promptId = "improved-v1",
        CancellationToken cancellationToken = default);
}
