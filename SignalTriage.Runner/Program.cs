using System.Text.Json;
using System.Text.Json.Serialization;
using SignalTriage.Core;

var options = RunnerOptions.Parse(args);
if (options.Help)
{
    Console.WriteLine("dotnet run --project SignalTriage.Runner -- [--prompt improved-v1] [--fixtures path] [--repeats 30] [--output path]");
    return 0;
}

var endpoint = Environment.GetEnvironmentVariable("Ai__Endpoint");
var key = Environment.GetEnvironmentVariable("Ai__ApiKey");
var model = Environment.GetEnvironmentVariable("Ai__Model") ?? "gpt-4o-mini";
if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(key))
{
    Console.Error.WriteLine("Set Ai__Endpoint and Ai__ApiKey before running an evaluation. No live calls were made.");
    return 2;
}

var fixtures = EvaluationFixtureLoader.Load(options.FixturesPath);
using var client = new OpenAiCompatibleChatClient(new HttpClient(), endpoint, key, model);
var assessor = new AssessmentService(client, new PromptRegistry());
var scores = new List<RubricCaseScore>();
var runId = Guid.NewGuid().ToString("N");
var stopwatch = System.Diagnostics.Stopwatch.StartNew();
var inputTokens = new List<long>();
var outputTokens = new List<long>();
var totalTokens = new List<long>();
var assessmentLatencies = new List<double>();

for (var repeat = 1; repeat <= options.Repeats; repeat++)
{
    foreach (var fixture in fixtures)
    {
        try
        {
            var result = await assessor.AssessAsync(fixture.Incident, options.Prompt,
                execution: new AssessmentExecutionContext(
                    Guid.NewGuid().ToString("N"), runId, repeat));
            scores.Add(EvaluationRubric.Score(fixture, result.Recommendation));
            if (result.InputTokens is not null) inputTokens.Add(result.InputTokens.Value);
            if (result.OutputTokens is not null) outputTokens.Add(result.OutputTokens.Value);
            if (result.TotalTokens is not null) totalTokens.Add(result.TotalTokens.Value);
            assessmentLatencies.Add(result.LatencyMs);
        }
        catch (InvalidOperationException)
        {
            scores.Add(EvaluationRubric.Score(fixture, null, invalidResponse: true));
        }
    }
}
stopwatch.Stop();
var aggregate = EvaluationRubric.Aggregate(scores);
var tokenUsage = inputTokens.Count == 0 && outputTokens.Count == 0 && totalTokens.Count == 0
    ? null
    : new
    {
        input = inputTokens.Count == 0 ? (long?)null : inputTokens.Sum(),
        output = outputTokens.Count == 0 ? (long?)null : outputTokens.Sum(),
        total = totalTokens.Count == 0 ? (long?)null : totalTokens.Sum(),
        observations = Math.Max(inputTokens.Count, Math.Max(outputTokens.Count, totalTokens.Count))
    };
var output = new
{
    runId, createdAtUtc = DateTimeOffset.UtcNow, prompt = options.Prompt,
    promptHash = new PromptRegistry().Get(options.Prompt).Hash,
    rubricVersion = EvaluationRubric.Version, model, fixtureCount = fixtures.Count,
    repeats = options.Repeats, tokenUsage,
    latencyMs = stopwatch.Elapsed.TotalMilliseconds,
    averageAssessmentLatencyMs = assessmentLatencies.Count == 0 ? (double?)null : assessmentLatencies.Average(),
    aggregate, scores
};
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.OutputPath))!);
await File.WriteAllTextAsync(options.OutputPath, JsonSerializer.Serialize(output,
    new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new JsonStringEnumConverter() } }));
Console.WriteLine(JsonSerializer.Serialize(aggregate, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
return 0;

internal sealed record RunnerOptions(string Prompt, string FixturesPath, int Repeats, string OutputPath, bool Help)
{
    public static RunnerOptions Parse(string[] args)
    {
        string? Value(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var path = Value("--fixtures") ?? Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "synthetic-incidents.json");
        return new(Value("--prompt") ?? "improved-v1", path, int.TryParse(Value("--repeats"), out var repeats) ? Math.Max(1, repeats) : 30,
            Value("--output") ?? Path.Combine("results", $"evaluation-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json"), args.Contains("--help"));
    }
}
