using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using SignalTriage.Core;

var options = RunnerOptions.Parse(args);
if (options.Help)
{
    Console.WriteLine("dotnet run --project SignalTriage.Runner -- [--prompt improved-v2] [--fixtures path] [--provider-fixtures path] [--api http://localhost:5000] [--repeats 30] [--smoke]");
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
var promptRegistry = new PromptRegistry();
var prompt = promptRegistry.Get(options.Prompt);
using var httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
using var directClient = new OpenAiCompatibleChatClient(new HttpClient(), endpoint, key, model);
var assessor = new AssessmentService(directClient, promptRegistry);
var providerFiles = Directory.Exists(options.ProviderFixturesPath)
    ? Directory.GetFiles(options.ProviderFixturesPath, "*.json").OrderBy(x => x).ToArray()
    : [];
var runId = options.ExperimentRunId ?? Guid.NewGuid().ToString("N");
var results = new List<object>();
var scores = new List<RubricCaseScore>();
var rawScores = new List<RubricCaseScore>();
var finalScores = new List<RubricCaseScore>();
var stopwatch = Stopwatch.StartNew();

for (var repeat = 1; repeat <= options.Repeats; repeat++)
{
    var casesThisRun = options.Smoke ? fixtures.Take(1).ToArray() : fixtures.ToArray();
    for (var index = 0; index < casesThisRun.Length; index++)
    {
        var fixture = casesThisRun[index];
        try
        {
            AssessmentResult result;
            if (!string.IsNullOrWhiteSpace(options.ApiUrl))
            {
                if (providerFiles.Length == 0)
                    throw new InvalidOperationException($"No provider fixtures found in '{options.ProviderFixturesPath}'.");
                var providerFile = providerFiles[index % providerFiles.Length];
                using var payload = JsonDocument.Parse(await File.ReadAllTextAsync(providerFile));
                var webhookUrl = $"{options.ApiUrl.TrimEnd('/')}/webhooks/{options.Provider}" +
                    $"?prompt={Uri.EscapeDataString(options.Prompt)}&runId={Uri.EscapeDataString(runId)}&iteration={repeat}";
                using var response = await httpClient.PostAsJsonAsync(
                    webhookUrl, payload.RootElement);
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                    throw new HttpRequestException($"Webhook returned {(int)response.StatusCode}: {body}");
                using var document = JsonDocument.Parse(body);
                result = document.RootElement.GetProperty("assessment")
                    .Deserialize<AssessmentResult>(CreateJsonOptions())
                    ?? throw new InvalidOperationException("Webhook response omitted assessment.");
            }
            else
            {
                result = await assessor.AssessAsync(fixture.Incident, options.Prompt,
                    execution: new AssessmentExecutionContext(Guid.NewGuid().ToString("N"), runId, repeat));
            }

            var pair = EvaluationRubric.ScoreRawAndFinal(fixture, result);
            rawScores.Add(pair.Raw);
            finalScores.Add(pair.Final);
            scores.Add(pair.Final);
            results.Add(new { fixture.CaseId, repeat, success = true, raw = pair.Raw, final = pair.Final,
                result.AssessmentId, result.InputTokens, result.OutputTokens, result.TotalTokens, result.LatencyMs });
        }
        catch (Exception exception) when (exception is InvalidOperationException or HttpRequestException or JsonException)
        {
            var invalid = EvaluationRubric.Score(fixture, null, invalidResponse: true);
            rawScores.Add(invalid);
            finalScores.Add(invalid);
            scores.Add(invalid);
            results.Add(new { fixture.CaseId, repeat, success = false, error = exception.Message, raw = invalid, final = invalid });
        }
    }
}

stopwatch.Stop();
var aggregate = EvaluationRubric.Aggregate(scores);
var output = new
{
    runId, createdAtUtc = DateTimeOffset.UtcNow, prompt = options.Prompt, promptHash = prompt.Hash,
    rubricVersion = EvaluationRubric.Version, model, fixtureCount = fixtures.Count,
    repeats = options.Repeats, smoke = options.Smoke, apiUrl = options.ApiUrl,
    rawAggregate = EvaluationRubric.Aggregate(rawScores),
    finalAggregate = EvaluationRubric.Aggregate(finalScores),
    aggregate, latencyMs = stopwatch.Elapsed.TotalMilliseconds, results
};
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.OutputPath))!);
await File.WriteAllTextAsync(options.OutputPath, JsonSerializer.Serialize(output,
    new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new JsonStringEnumConverter() } }));
Console.WriteLine(JsonSerializer.Serialize(aggregate, CreateJsonOptions()));
return 0;

static JsonSerializerOptions CreateJsonOptions() => new(JsonSerializerDefaults.Web)
{
    Converters = { new JsonStringEnumConverter() }
};

internal sealed record RunnerOptions(string Prompt, string FixturesPath, string ProviderFixturesPath,
    string? ApiUrl, string Provider, int Repeats, string OutputPath, string? ExperimentRunId, bool Smoke, bool Help)
{
    public static RunnerOptions Parse(string[] args)
    {
        string? Value(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var fixturePath = Value("--fixtures") ?? Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "synthetic-incidents.json");
        var providerPath = Value("--provider-fixtures") ?? Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "provider");
        var repeats = int.TryParse(Value("--repeats"), out var parsed) ? Math.Max(1, parsed) : 30;
        return new(Value("--prompt") ?? "improved-v2", fixturePath, providerPath, Value("--api"),
            Value("--provider") ?? "newrelic", repeats, Value("--output") ??
            Path.Combine("results", $"evaluation-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json"),
            Value("--run-id"), args.Contains("--smoke"), args.Contains("--help"));
    }
}
