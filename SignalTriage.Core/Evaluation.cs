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
}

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
    public double InvalidResponseRate => TotalCases == 0 ? 0 : (double)InvalidResponses / TotalCases;
    public double TeamRoutingAccuracy => ScoredCases == 0 ? 0 : (double)TeamRoutingCorrect / ScoredCases;
    public double ActionRoutingAccuracy => ScoredCases == 0 ? 0 : (double)ActionRoutingCorrect / ScoredCases;
}

public static class EvaluationRubric
{
    public const string Version = "rubric-v2";

    public static RubricCaseScore Score(EvaluationFixture fixture, AssessmentRecommendation? recommendation,
        bool invalidResponse = false)
    {
        if (invalidResponse || recommendation is null)
            return new(fixture.CaseId, false, false, false, fixture.CriticalUnderTriage, true, fixture.Ambiguous);

        var severityCorrect = recommendation.RecommendedSeverity == fixture.ExpectedSeverity;
        var teamCorrect = fixture.AcceptedOwningTeams.Any(x =>
            string.Equals(x, recommendation.OwningTeam, StringComparison.OrdinalIgnoreCase)) ||
            fixture.AcceptedOwningTeamIds.Any(x =>
                string.Equals(x, recommendation.OwningTeamId, StringComparison.OrdinalIgnoreCase));
        var pathCorrect = fixture.AcceptedResponsePaths.Any(x =>
            string.Equals(x, recommendation.ResponsePath, StringComparison.OrdinalIgnoreCase));
        var actionCorrect = pathCorrect || fixture.AcceptedActionIds.Any(expected =>
            recommendation.RecommendedActionIds?.Contains(expected, StringComparer.OrdinalIgnoreCase) == true);
        var underTriage = fixture.CriticalUnderTriage &&
            recommendation.RecommendedSeverity < AlertSeverity.Critical;
        return new(fixture.CaseId, severityCorrect, teamCorrect && actionCorrect, underTriage,
            fixture.CriticalUnderTriage, false, fixture.Ambiguous)
        {
            TeamRoutingCorrect = teamCorrect,
            ActionRoutingCorrect = actionCorrect
        };
    }

    public static EvaluationScorePair ScoreRawAndFinal(EvaluationFixture fixture, AssessmentResult result) =>
        new(Score(fixture, result.RawRecommendation), Score(fixture, result.Recommendation));

    public static EvaluationAggregate Aggregate(IEnumerable<RubricCaseScore> scores)
    {
        var list = scores.ToArray();
        var scored = list.Count(x => !x.InvalidResponse);
        var critical = list.Count(x => x.CriticalUnderTriage);
        var criticalCases = list.Count(x => x.CriticalCase);
        return new EvaluationAggregate(list.Length, scored, list.Count(x => x.SeverityCorrect),
            list.Count(x => x.RoutingCorrect), critical, list.Count(x => x.InvalidResponse),
            list.Count(x => x.Ambiguous))
        {
            CriticalCases = criticalCases,
            TeamRoutingCorrect = list.Count(x => x.TeamRoutingCorrect),
            ActionRoutingCorrect = list.Count(x => x.ActionRoutingCorrect)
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
