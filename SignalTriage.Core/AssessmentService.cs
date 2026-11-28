using System.Text.Json;
using Microsoft.Extensions.AI;

namespace SignalTriage.Core;

public sealed class AssessmentService(IChatClient chatClient, PromptRegistry prompts) : IIncidentAssessor
{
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
        var response = await chatClient.GetResponseAsync(
            $"{prompt.Content}\n\nIncident context (do not invent missing facts):\n{input}",
            cancellationToken: cancellationToken);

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

        return new(incident.Id, incident.AlertSeverity, rawRecommendation, recommendation, prompt.Id, prompt.Hash,
            guardrailApplied, DateTimeOffset.UtcNow);
    }
}
