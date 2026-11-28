namespace SignalTriage.Core;

public sealed class PromptRegistry
{
    private static readonly IReadOnlyDictionary<string, PromptDefinition> Prompts =
        new Dictionary<string, PromptDefinition>(StringComparer.Ordinal)
        {
            ["baseline-v1"] = new("baseline-v1",
                "Assess this incident and recommend a severity, owning team, response path, rationale, evidence, and uncertainty. Return JSON."),
            ["improved-v1"] = new("improved-v1",
                """
                Assess the incident as an advisory recommendation. Preserve the original alert severity and never suppress or downgrade a critical alert.
                Use explicit evidence from impact, error history, deployments, and dependencies. Separate facts from uncertainty.
                Recommend the least risky severity supported by customer/business impact, route to the team most likely to act, and choose a response/notification path.
                Return only JSON with recommendedSeverity (Low|Medium|High|Critical), owningTeam, responsePath, rationale, evidence (array), and uncertainty (array).
                """)
        };

    public PromptDefinition Get(string id) =>
        Prompts.TryGetValue(id, out var prompt)
            ? prompt
            : throw new ArgumentException($"Unknown prompt version '{id}'.", nameof(id));
}
