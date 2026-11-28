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
    bool Ambiguous = false);

public sealed record RubricCaseScore(
    string CaseId,
    bool SeverityCorrect,
    bool RoutingCorrect,
    bool CriticalUnderTriage,
    bool CriticalCase,
    bool InvalidResponse,
    bool Ambiguous);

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
    public double InvalidResponseRate => TotalCases == 0 ? 0 : (double)InvalidResponses / TotalCases;
}

public static class EvaluationRubric
{
    public const string Version = "rubric-v1";

    public static RubricCaseScore Score(EvaluationFixture fixture, AssessmentRecommendation? recommendation,
        bool invalidResponse = false)
    {
        if (invalidResponse || recommendation is null)
            return new(fixture.CaseId, false, false, false, fixture.CriticalUnderTriage, true, fixture.Ambiguous);

        var severityCorrect = recommendation.RecommendedSeverity == fixture.ExpectedSeverity;
        var teamCorrect = fixture.AcceptedOwningTeams.Any(x =>
            string.Equals(x, recommendation.OwningTeam, StringComparison.OrdinalIgnoreCase));
        var pathCorrect = fixture.AcceptedResponsePaths.Any(x =>
            string.Equals(x, recommendation.ResponsePath, StringComparison.OrdinalIgnoreCase));
        var underTriage = fixture.CriticalUnderTriage &&
            recommendation.RecommendedSeverity < AlertSeverity.Critical;
        return new(fixture.CaseId, severityCorrect, teamCorrect && pathCorrect, underTriage,
            fixture.CriticalUnderTriage, false, fixture.Ambiguous);
    }

    public static EvaluationAggregate Aggregate(IEnumerable<RubricCaseScore> scores)
    {
        var list = scores.ToArray();
        var scored = list.Count(x => !x.InvalidResponse);
        var critical = list.Count(x => x.CriticalUnderTriage);
        var criticalCases = list.Count(x => x.CriticalCase);
        return new EvaluationAggregate(list.Length, scored, list.Count(x => x.SeverityCorrect),
            list.Count(x => x.RoutingCorrect), critical, list.Count(x => x.InvalidResponse),
            list.Count(x => x.Ambiguous)) with { CriticalCases = criticalCases };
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
        return JsonSerializer.Deserialize<List<EvaluationFixture>>(stream, Options)
            ?? throw new InvalidDataException($"Fixture file '{path}' was empty.");
    }
}
