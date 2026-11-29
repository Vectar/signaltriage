using System.Text.Json;
using System.Text.Json.Serialization;

namespace SignalTriage.Core;

public sealed record AssessmentAuditEvent(
    string Event,
    DateTimeOffset TimestampUtc,
    string AssessmentId,
    string IncidentId,
    string PromptId,
    string PromptHash,
    string? ExperimentRunId = null,
    int? Iteration = null,
    string? ModelId = null,
    long? InputTokens = null,
    long? OutputTokens = null,
    long? TotalTokens = null,
    IncidentContext? Input = null,
    string? RawModelOutput = null,
    AssessmentRecommendation? RawRecommendation = null,
    AssessmentRecommendation? Recommendation = null,
    IReadOnlyList<string>? GuardrailInterventions = null,
    bool GuardrailApplied = false,
    double? LatencyMs = null,
    string? Error = null,
    string? AlertSourceProvider = null,
    string? ExternalAlertId = null,
    string? NormalizationOutcome = null,
    string? EnrichmentOutcome = null,
    IReadOnlyList<ContextEnhancementRequest>? ContextEnhancementRequests = null);

public interface IAssessmentAuditLog
{
    Task WriteAsync(AssessmentAuditEvent auditEvent, CancellationToken cancellationToken = default);
}

public sealed class JsonlAssessmentAuditLog(string path) : IAssessmentAuditLog
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        WriteIndented = false
    };
    private readonly SemaphoreSlim gate = new(1, 1);

    public async Task WriteAsync(AssessmentAuditEvent auditEvent, CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var line = JsonSerializer.Serialize(auditEvent, Options) + Environment.NewLine;
        await gate.WaitAsync(cancellationToken);
        try
        {
            await File.AppendAllTextAsync(path, line, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }
}
