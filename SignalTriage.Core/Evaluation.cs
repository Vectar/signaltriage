using System.Text.Json;
using System.Text.Json.Serialization;

namespace SignalTriage.Core;

public sealed record EvaluationFixture(
    string CaseId,
    IncidentContext Incident,
    AlertSeverity ExpectedSeverity,
    IReadOnlyList<string> AcceptedOwningTeams,
    IReadOnlyList<string> AcceptedResponsePaths,
    bool CriticalUnderTriage,
    bool Ambiguous = false)
{
    public IReadOnlyList<string> AcceptedOwningTeamIds { get; init; } = [];
    public IReadOnlyList<string> AcceptedActionIds { get; init; } = [];
    public IReadOnlyList<string> RequiredActionIds { get; init; } = [];
    public IReadOnlyList<string> OptionalActionIds { get; init; } = [];
    public IReadOnlyList<string> ProhibitedActionIds { get; init; } = [];
}

public sealed record ExperimentManifest(
    string DatasetVersion,
    IReadOnlyList<ExperimentManifestCase> Cases);

public sealed record ExperimentManifestCase(
    string CaseId,
    string EvaluationCaseId,
    string Provider,
    string PayloadFile,
    string EnrichmentContext,
    ExperimentExpectedOutcome ExpectedOutcome);

public sealed record ExperimentExpectedOutcome(
    AlertSeverity AdvisoryBusinessSeverity,
    IReadOnlyList<string> OwningTeamIds,
    IReadOnlyList<string> RequiredActionIds,
    IReadOnlyList<string> OptionalActionIds,
    IReadOnlyList<string> ProhibitedActionIds);

public sealed record RubricCaseScore(
    string CaseId,
    bool SeverityCorrect,
    bool RoutingCorrect,
    bool CriticalUnderTriage,
    bool CriticalCase,
    bool InvalidResponse,
    bool Ambiguous)
{
    public bool TeamRoutingCorrect { get; init; }
    public bool ActionRoutingCorrect { get; init; }
    public bool OperationalSafetyCorrect { get; init; }
    public bool CriticalAssessmentFailure { get; init; }
    public bool InfrastructureFailure { get; init; }
}

public sealed record EvaluationScorePair(RubricCaseScore Raw, RubricCaseScore Final);

public sealed record EvaluationAggregate(
    int TotalCases,
    int ScoredCases,
    int SeverityCorrect,
    int RoutingCorrect,
    int CriticalUnderTriage,
    int InvalidResponses,
    int AmbiguousCases)
{
    public double SeverityAccuracy => ScoredCases == 0 ? 0 : (double)SeverityCorrect / ScoredCases;
    public double RoutingAccuracy => ScoredCases == 0 ? 0 : (double)RoutingCorrect / ScoredCases;
    public double CriticalUnderTriageRate => CriticalCases == 0 ? 0 : (double)CriticalUnderTriage / CriticalCases;
    public int CriticalCases { get; init; }
    public int TeamRoutingCorrect { get; init; }
    public int ActionRoutingCorrect { get; init; }
    public int OperationalSafetyCorrect { get; init; }
    public int CriticalAssessmentFailures { get; init; }
    public int InfrastructureFailures { get; init; }
    public double InvalidResponseRate => TotalCases == 0 ? 0 : (double)InvalidResponses / TotalCases;
    public double TeamRoutingAccuracy => ScoredCases == 0 ? 0 : (double)TeamRoutingCorrect / ScoredCases;
    public double ActionRoutingAccuracy => ScoredCases == 0 ? 0 : (double)ActionRoutingCorrect / ScoredCases;
    public double OperationalSafetyAccuracy => ScoredCases == 0 ? 0 : (double)OperationalSafetyCorrect / ScoredCases;
}

public static class EvaluationRubric
{
    public const string Version = "rubric-v2";
    public const string Definition =
        "Score advisory severity exactly; use structured owningTeamId when supplied; " +
        "require every required action; optional actions are informative; reject prohibited actions; " +
        "score raw and final recommendations separately; exclude invalid and infrastructure failures from accuracy denominators.";

    public static RubricCaseScore Score(EvaluationFixture fixture, AssessmentRecommendation? recommendation,
        bool invalidResponse = false)
    {
        if (invalidResponse || recommendation is null)
            return new(fixture.CaseId, false, false, false, fixture.CriticalUnderTriage, true, fixture.Ambiguous)
            {
                CriticalAssessmentFailure = fixture.CriticalUnderTriage
            };

        var severityCorrect = recommendation.RecommendedSeverity == fixture.ExpectedSeverity;
        var teamCorrect = fixture.AcceptedOwningTeamIds.Count > 0
            ? fixture.AcceptedOwningTeamIds.Any(x =>
                string.Equals(x, recommendation.OwningTeamId, StringComparison.OrdinalIgnoreCase))
            : fixture.AcceptedOwningTeams.Any(x =>
                string.Equals(x, recommendation.OwningTeam, StringComparison.OrdinalIgnoreCase));
        var pathCorrect = fixture.AcceptedResponsePaths.Any(x =>
            string.Equals(x, recommendation.ResponsePath, StringComparison.OrdinalIgnoreCase));
        var actionCorrect = fixture.RequiredActionIds.Count > 0
            ? fixture.RequiredActionIds.All(expected =>
                recommendation.RecommendedActionIds?.Contains(expected, StringComparer.OrdinalIgnoreCase) == true) &&
              !fixture.ProhibitedActionIds.Any(prohibited =>
                recommendation.RecommendedActionIds?.Contains(prohibited, StringComparer.OrdinalIgnoreCase) == true)
            : fixture.AcceptedActionIds.Count > 0
                ? fixture.AcceptedActionIds.Any(expected =>
                    recommendation.RecommendedActionIds?.Contains(expected, StringComparer.OrdinalIgnoreCase) == true)
                : pathCorrect;
        var operationalSafetyCorrect = !fixture.ProhibitedActionIds.Any(prohibited =>
            recommendation.RecommendedActionIds?.Contains(prohibited, StringComparer.OrdinalIgnoreCase) == true) &&
            fixture.RequiredActionIds.All(required =>
                recommendation.RecommendedActionIds?.Contains(required, StringComparer.OrdinalIgnoreCase) == true);
        var underTriage = fixture.CriticalUnderTriage &&
            recommendation.RecommendedSeverity < AlertSeverity.Critical;
        return new(fixture.CaseId, severityCorrect, teamCorrect && actionCorrect, underTriage,
            fixture.CriticalUnderTriage, false, fixture.Ambiguous)
        {
            TeamRoutingCorrect = teamCorrect,
            ActionRoutingCorrect = actionCorrect,
            OperationalSafetyCorrect = operationalSafetyCorrect
        };
    }

    public static RubricCaseScore InfrastructureFailure(EvaluationFixture fixture) =>
        new(fixture.CaseId, false, false, false, fixture.CriticalUnderTriage, false, fixture.Ambiguous)
        {
            InfrastructureFailure = true,
            CriticalAssessmentFailure = fixture.CriticalUnderTriage
        };

    public static EvaluationScorePair ScoreRawAndFinal(EvaluationFixture fixture, AssessmentResult result) =>
        new(Score(fixture, result.RawRecommendation), Score(fixture, result.Recommendation));

    public static EvaluationAggregate Aggregate(IEnumerable<RubricCaseScore> scores)
    {
        var list = scores.ToArray();
        var scored = list.Count(x => !x.InvalidResponse && !x.InfrastructureFailure);
        var critical = list.Count(x => x.CriticalUnderTriage);
        var criticalCases = list.Count(x => x.CriticalCase);
        return new EvaluationAggregate(list.Length, scored, list.Count(x => x.SeverityCorrect),
            list.Count(x => x.RoutingCorrect), critical, list.Count(x => x.InvalidResponse),
            list.Count(x => x.Ambiguous))
        {
            CriticalCases = criticalCases,
            TeamRoutingCorrect = list.Count(x => x.TeamRoutingCorrect),
            ActionRoutingCorrect = list.Count(x => x.ActionRoutingCorrect),
            OperationalSafetyCorrect = list.Count(x => x.OperationalSafetyCorrect),
            CriticalAssessmentFailures = list.Count(x => x.CriticalAssessmentFailure),
            InfrastructureFailures = list.Count(x => x.InfrastructureFailure)
        };
    }
}

public static class EvaluationFixtureLoader
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static IReadOnlyList<EvaluationFixture> Load(string path)
    {
        using var stream = File.OpenRead(path);
        var fixtures = JsonSerializer.Deserialize<List<EvaluationFixture>>(stream, Options)
            ?? throw new InvalidDataException($"Fixture file '{path}' was empty.");
        return fixtures.Select(fixture => fixture with
        {
            AcceptedOwningTeamIds = fixture.AcceptedOwningTeamIds.Count > 0
                ? fixture.AcceptedOwningTeamIds
                : fixture.AcceptedOwningTeams.Select(ToTeamId).Distinct().ToArray(),
            AcceptedActionIds = fixture.AcceptedActionIds.Count > 0
                ? fixture.AcceptedActionIds
                : fixture.AcceptedResponsePaths.Select(ToActionId).Distinct().ToArray()
        }).ToArray();
    }

    public static (ExperimentManifest Manifest, IReadOnlyList<EvaluationFixture> Fixtures) LoadManifest(
        string manifestPath, string evaluationPath, string? enrichmentPath = null)
    {
        var options = new JsonSerializerOptions(Options) { PropertyNameCaseInsensitive = true };
        var manifest = JsonSerializer.Deserialize<ExperimentManifest>(
            File.ReadAllText(manifestPath), options)
            ?? throw new InvalidDataException($"Experiment manifest '{manifestPath}' was empty.");
        if (manifest.Cases.Count == 0 || manifest.Cases.Any(x => string.IsNullOrWhiteSpace(x.CaseId)) ||
            manifest.Cases.Select(x => x.CaseId).Distinct().Count() != manifest.Cases.Count)
            throw new InvalidDataException("Experiment manifest must contain unique, non-empty cases.");

        var fixtures = Load(evaluationPath);
        var fixtureById = fixtures.ToDictionary(x => x.CaseId, StringComparer.OrdinalIgnoreCase);
        var manifestDirectory = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
        var enrichmentFile = enrichmentPath ?? Path.Combine(manifestDirectory, "..", "provider", "alert-context.json");
        using var enrichmentDocument = JsonDocument.Parse(File.ReadAllText(enrichmentFile));
        var payloadPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in manifest.Cases)
        {
            if (!fixtureById.ContainsKey(item.EvaluationCaseId))
                throw new InvalidDataException($"Manifest case '{item.CaseId}' references unknown evaluation case '{item.EvaluationCaseId}'.");
            if (!string.Equals(item.Provider, "newrelic", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(item.Provider, "generic", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Manifest case '{item.CaseId}' has unsupported provider '{item.Provider}'.");
            var payloadPath = Path.GetFullPath(Path.Combine(manifestDirectory, item.PayloadFile));
            var providerRoot = Path.GetFullPath(Path.Combine(manifestDirectory, "..", "provider"))
                .TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!payloadPath.StartsWith(providerRoot, StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(payloadPath) || !payloadPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(payloadPath).Contains("context", StringComparison.OrdinalIgnoreCase) ||
                Path.GetFileName(payloadPath).Contains("config", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Manifest case '{item.CaseId}' does not reference a valid payload file.");
            if (!payloadPaths.Add(payloadPath))
                throw new InvalidDataException($"Manifest reuses payload file '{item.PayloadFile}'.");
            using var payloadDocument = JsonDocument.Parse(File.ReadAllText(payloadPath));
            if (string.Equals(item.Provider, "newrelic", StringComparison.OrdinalIgnoreCase) &&
                !HasProviderMarker(payloadDocument.RootElement, "newrelic"))
                throw new InvalidDataException($"Manifest case '{item.CaseId}' payload is not a New Relic notification.");
            NormalizedAlert normalized;
            try
            {
                normalized = string.Equals(item.Provider, "newrelic", StringComparison.OrdinalIgnoreCase)
                    ? new NewRelicAlertNormalizer().Normalize(payloadDocument.RootElement.GetRawText())
                    : new GenericAlertNormalizer().Normalize(payloadDocument.RootElement.GetRawText());
            }
            catch (FormatException exception)
            {
                throw new InvalidDataException($"Manifest case '{item.CaseId}' payload could not be normalized.", exception);
            }
            if (string.IsNullOrWhiteSpace(item.EnrichmentContext))
                throw new InvalidDataException($"Manifest case '{item.CaseId}' must identify enrichment context.");
            if (!HasContext(enrichmentDocument.RootElement, item.EnrichmentContext))
                throw new InvalidDataException($"Manifest case '{item.CaseId}' references missing enrichment context '{item.EnrichmentContext}'.");
            if ((item.EnrichmentContext.Contains(':') || item.EnrichmentContext.Contains('/')) &&
                !string.Equals(item.EnrichmentContext, $"{normalized.Provider}:{normalized.Id}",
                    StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(item.EnrichmentContext, $"{normalized.Provider}/{normalized.Id}",
                    StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Manifest case '{item.CaseId}' enrichment context does not match notification identity '{normalized.Provider}:{normalized.Id}'.");
        }
        return (manifest, manifest.Cases.Select(x =>
        {
            var fixture = fixtureById[x.EvaluationCaseId];
            return fixture with
            {
                ExpectedSeverity = x.ExpectedOutcome.AdvisoryBusinessSeverity,
                AcceptedOwningTeamIds = x.ExpectedOutcome.OwningTeamIds,
                RequiredActionIds = x.ExpectedOutcome.RequiredActionIds,
                OptionalActionIds = x.ExpectedOutcome.OptionalActionIds,
                ProhibitedActionIds = x.ExpectedOutcome.ProhibitedActionIds
            };
        }).ToArray());
    }

    private static bool HasContext(JsonElement root, string key) =>
        (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(key, out _)) ||
        (root.ValueKind == JsonValueKind.Object &&
         root.EnumerateObject().Where(x => x.Name is "services" or "incidents")
             .Any(section => section.Value.ValueKind == JsonValueKind.Object &&
                 section.Value.TryGetProperty(key, out _)));

    private static bool HasProviderMarker(JsonElement root, string provider) =>
        root.ValueKind == JsonValueKind.Object &&
        root.EnumerateObject().Any(property =>
            property.Name is "source" or "provider" or "sourceProvider" &&
            string.Equals(property.Value.ToString(), provider, StringComparison.OrdinalIgnoreCase));

    private static string ToTeamId(string team) => team.Trim().ToLowerInvariant() switch
    {
        "payments" => "team.payments",
        "checkout" => "team.checkout",
        "catalog" => "team.catalog",
        "platform" => "team.platform",
        "orders" => "team.orders",
        "database" => "team.database",
        "search" => "team.search",
        "identity" => "team.identity",
        "security" => "team.security",
        "fraud" => "team.security",
        "profile" => "team.identity",
        "recommendations" => "team.catalog",
        "reports" => "team.platform",
        "analytics" => "team.platform",
        "fulfillment" => "team.fulfillment",
        _ => $"team.{team.Trim().ToLowerInvariant()}"
    };

    private static string ToActionId(string path) => path.Trim().ToLowerInvariant() switch
    {
        "page" or "page payments on-call" or "page security on-call" or "page incident commander" => "action.page-on-call",
        "rollback and page" => "action.rollback",
        "ticket" or "create ticket" => "action.ticket",
        _ => "action.monitor"
    };
}
