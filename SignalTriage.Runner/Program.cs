using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenTelemetry;
using OpenTelemetry.Trace;
using SignalTriage.Core;
using SignalTriage.Runner;

EnvironmentConfiguration.LoadPersistedVariables();
var options = RunnerOptions.Parse(args);
if (options.Help)
{
    Console.WriteLine("dotnet run --project SignalTriage.Runner -- [--prompt improved-v2] [--manifest path] [--api http://localhost:5000] [--repeats 30] [--smoke]");
    return 0;
}

static async Task PublishContextEnhancementEventsAsync(NewRelicEventPublisher publisher, Activity? activity,
    EvaluationFixture fixture, AssessmentResult assessment, string runId, int iteration, string promptId,
    string promptHash, bool captureContent, List<string> failures)
{
    foreach (var request in assessment.ContextEnhancementRequests ?? [])
    {
        await PublishEventAsync(publisher, new
        {
            eventType = "llmcontextenhancement",
            application = Environment.GetEnvironmentVariable("OTEL_SERVICE_NAME") ?? "signaltriage",
            experimentRunId = runId,
            assessmentId = assessment.AssessmentId,
            caseId = fixture.CaseId,
            iteration,
            promptId,
            promptHash,
            contextVersion = "alert-context-v1",
            contextHash = Hash(JsonSerializer.Serialize(fixture.Incident)),
            category = request.Category,
            question = captureContent ? request.Question : null,
            reason = captureContent ? request.Reason : null,
            impact = captureContent ? request.Impact : null,
            suggestedField = captureContent ? request.SuggestedField : null,
            suggestedSource = captureContent ? request.SuggestedSource : null,
            modelId = assessment.ModelId,
            traceId = activity?.TraceId.ToString() ?? Activity.Current?.TraceId.ToString() ?? "none",
            spanId = activity?.SpanId.ToString() ?? Activity.Current?.SpanId.ToString() ?? "none"
        }, failures);
    }
}

static async Task PublishCriterionEventsAsync(NewRelicEventPublisher publisher, Activity? activity,
    EvaluationFixture fixture, AssessmentResult? assessment, RubricEvaluation evaluation,
    RubricDefinition rubric, string runId, int iteration, string promptId, string promptHash,
    string datasetHash, bool captureContent, List<string> failures)
{
    foreach (var criterion in evaluation.Criteria)
    {
        await PublishEventAsync(publisher, new
        {
            eventType = "llmrubriccriterion",
            application = Environment.GetEnvironmentVariable("OTEL_SERVICE_NAME") ?? "signaltriage",
            experimentRunId = runId,
            assessmentId = assessment?.AssessmentId ?? "none",
            caseId = fixture.CaseId,
            iteration,
            promptId,
            promptHash,
            rubricId = rubric.RubricId,
            rubricVersion = rubric.Version,
            rubricHash = rubric.ContentHash,
            contextVersion = "alert-context-v1",
            contextHash = Hash(JsonSerializer.Serialize(fixture.Incident)),
            datasetHash,
            criterionId = criterion.CriterionId,
            criterionName = criterion.CriterionName,
            evaluationMethod = criterion.EvaluationMethod,
            evaluationTarget = criterion.EvaluationTarget,
            evaluationStatus = criterion.EvaluationStatus,
            expectedValue = captureContent ? criterion.ExpectedValue : null,
            actualValue = captureContent ? criterion.ActualValue : null,
            score = criterion.Score,
            maximumScore = criterion.MaximumScore,
            passingScore = criterion.PassingScore,
            passed = criterion.Passed,
            explanation = captureContent ? criterion.Explanation : null,
            modelId = assessment?.ModelId ?? "none",
            judgeModelId = criterion.JudgeModelId,
            judgePromptVersion = criterion.JudgePromptVersion,
            judgePromptHash = criterion.JudgePromptHash,
            judgeEvaluationId = criterion.JudgeEvaluationId,
            traceId = activity?.TraceId.ToString() ?? Activity.Current?.TraceId.ToString() ?? "none",
            spanId = activity?.SpanId.ToString() ?? Activity.Current?.SpanId.ToString() ?? "none",
            error = captureContent || criterion.Error is null ? criterion.Error : "Details omitted because content capture is disabled.",
            supportingEvidence = captureContent ? criterion.SupportingEvidence : null
        }, failures);
    }
}

static async Task PublishEventAsync<T>(NewRelicEventPublisher publisher, T payload, List<string> failures)
{
    try
    {
        await publisher.PublishAsync(payload);
    }
    catch (NewRelicEventPublishException exception)
    {
        failures.Add(exception.Message);
        Console.Error.WriteLine($"New Relic event publication failed: {exception.Message}");
    }
}

var endpoint = Environment.GetEnvironmentVariable("Ai__Endpoint");
var key = Environment.GetEnvironmentVariable("Ai__ApiKey");
var model = Environment.GetEnvironmentVariable("Ai__Model") ?? "gpt-4o-mini";
var newRelicAccountId = Environment.GetEnvironmentVariable("NewRelic__AccountId");
var newRelicApiKey = Environment.GetEnvironmentVariable("NewRelic__ApiKey");
var newRelicRegion = Environment.GetEnvironmentVariable("NewRelic__Region") ?? "US";
var judgeEndpoint = Environment.GetEnvironmentVariable("Judge__Endpoint") ?? endpoint;
var judgeKey = Environment.GetEnvironmentVariable("Judge__ApiKey") ?? key;
var judgeModel = Environment.GetEnvironmentVariable("Judge__Model") ?? model;
var captureContent = bool.Parse(Environment.GetEnvironmentVariable("SignalTriage__CaptureContent") ?? "false");
if (string.IsNullOrWhiteSpace(endpoint) || string.IsNullOrWhiteSpace(key))
{
    Console.Error.WriteLine("Set Ai__Endpoint and Ai__ApiKey before running an evaluation. No live calls were made.");
    return 2;
}
if (string.IsNullOrWhiteSpace(newRelicAccountId) || string.IsNullOrWhiteSpace(newRelicApiKey))
{
    Console.Error.WriteLine("Set NewRelic__AccountId and NewRelic__ApiKey before running an evaluation. No live calls were made.");
    return 2;
}

var (manifest, fixtures) = EvaluationFixtureLoader.LoadManifest(options.ManifestPath, options.FixturesPath);
var rubric = RubricDefinitionLoader.Load(options.RubricPath);
var promptRegistry = new PromptRegistry();
var prompt = promptRegistry.Get(options.Prompt);
using var httpClient = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
using var directClient = new OpenAiCompatibleChatClient(new HttpClient(), endpoint, key, model);
var assessor = new AssessmentService(directClient, promptRegistry, captureContent: captureContent);
var manifestDirectory = Path.GetDirectoryName(Path.GetFullPath(options.ManifestPath))!;
var runId = options.ExperimentRunId ?? Guid.NewGuid().ToString("N");
using var telemetry = RunnerTelemetry.Configure(Sdk.CreateTracerProviderBuilder())
    .AddOtlpExporter()
    .Build();
using var newRelicEventClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
var newRelicEvents = new NewRelicEventPublisher(newRelicEventClient, newRelicAccountId, newRelicApiKey, newRelicRegion);
var judgeClient = string.Equals(options.EvaluationMode, "hybrid", StringComparison.OrdinalIgnoreCase)
    ? new OpenAiCompatibleChatClient(new HttpClient(), judgeEndpoint!, judgeKey!, judgeModel)
    : null;
var experimentSource = new ActivitySource("SignalTriage.Experiment");
var results = new List<object>();
var scores = new List<RubricCaseScore>();
var rawScores = new List<RubricCaseScore>();
var finalScores = new List<RubricCaseScore>();
var telemetryPublishFailures = new List<string>();
var criterionResults = new List<RubricCriterionResult>();
var datasetHash = ComputeDatasetHash(options.ManifestPath, manifest, manifestDirectory);
var stopwatch = Stopwatch.StartNew();

for (var repeat = 1; repeat <= options.Repeats; repeat++)
{
    var caseCount = options.Smoke ? 1 : manifest.Cases.Count;
    var casesThisRun = fixtures.Take(caseCount).ToArray();
    for (var index = 0; index < casesThisRun.Length; index++)
    {
        var fixture = casesThisRun[index];
        using var activity = experimentSource.StartActivity("experiment.assessment");
        activity?.SetTag("signaltriage.experiment_run_id", runId);
        activity?.SetTag("signaltriage.iteration", repeat);
        activity?.SetTag("signaltriage.case_id", fixture.CaseId);
        activity?.SetTag("signaltriage.prompt_id", options.Prompt);
        activity?.SetTag("signaltriage.prompt_hash", prompt.Hash);
        activity?.SetTag("signaltriage.rubric_version", EvaluationRubric.Version);
        try
        {
            AssessmentResult result;
            if (!string.IsNullOrWhiteSpace(options.ApiUrl))
            {
                var manifestCase = manifest.Cases[index];
                var providerFile = Path.GetFullPath(Path.Combine(manifestDirectory, manifestCase.PayloadFile));
                using var payload = JsonDocument.Parse(await File.ReadAllTextAsync(providerFile));
                var webhookUrl = $"{options.ApiUrl.TrimEnd('/')}/webhooks/{manifestCase.Provider}" +
                    $"?prompt={Uri.EscapeDataString(options.Prompt)}&runId={Uri.EscapeDataString(runId)}&iteration={repeat}";
                using var response = await httpClient.PostAsJsonAsync(
                    webhookUrl, payload.RootElement);
                var body = await response.Content.ReadAsStringAsync();
                if (!response.IsSuccessStatusCode)
                    throw new ExperimentRequestException(
                        $"Webhook returned {(int)response.StatusCode}: {body}",
                        response.StatusCode != System.Net.HttpStatusCode.UnprocessableEntity);
                using var document = JsonDocument.Parse(body);
                result = document.RootElement.GetProperty("assessment")
                    .Deserialize<AssessmentResult>(CreateJsonOptions())
                    ?? throw new InvalidOperationException("Webhook response omitted assessment.");
                if (!string.Equals(result.PromptId, options.Prompt, StringComparison.Ordinal) ||
                    !string.Equals(result.PromptHash, prompt.Hash, StringComparison.Ordinal))
                    throw new InvalidOperationException(
                        $"API prompt mismatch. Requested {options.Prompt}/{prompt.Hash}, received {result.PromptId}/{result.PromptHash}.");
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
            activity?.SetTag("signaltriage.assessment_id", result.AssessmentId);
            activity?.SetTag("gen_ai.response.model", result.ModelId);
            activity?.SetTag("signaltriage.severity_correct", pair.Final.SeverityCorrect);
            activity?.SetTag("signaltriage.team_routing_correct", pair.Final.TeamRoutingCorrect);
            activity?.SetTag("signaltriage.raw_severity_correct", pair.Raw.SeverityCorrect);
            activity?.SetTag("signaltriage.final_severity_correct", pair.Final.SeverityCorrect);
            activity?.SetTag("signaltriage.raw_action_correct", pair.Raw.ActionRoutingCorrect);
            activity?.SetTag("signaltriage.final_action_correct", pair.Final.ActionRoutingCorrect);
            activity?.SetTag("signaltriage.raw_critical_under_triage", pair.Raw.CriticalUnderTriage);
            activity?.SetTag("signaltriage.final_critical_under_triage", pair.Final.CriticalUnderTriage);
            activity?.SetTag("signaltriage.operational_safety_correct", pair.Final.OperationalSafetyCorrect);
            activity?.SetTag("signaltriage.guardrail_intervention_count", result.GuardrailInterventions.Count);
            activity?.SetTag("signaltriage.assessment_success", true);
            var evaluation = await new RubricEvaluationEngine().EvaluateAsync(rubric, fixture, result,
                options.EvaluationMode, judgeClient, judgeModel);
            criterionResults.AddRange(evaluation.Criteria);
            await PublishRubricEventAsync(newRelicEvents, activity, fixture, result, pair, runId, repeat,
                options.Prompt, prompt.Hash, rubric, "success", telemetryPublishFailures);
            await PublishCriterionEventsAsync(newRelicEvents, activity, fixture, result, evaluation, rubric,
                runId, repeat, options.Prompt, prompt.Hash,
                datasetHash, captureContent, telemetryPublishFailures);
            await PublishContextEnhancementEventsAsync(newRelicEvents, activity, fixture, result, runId,
                repeat, options.Prompt, prompt.Hash, captureContent, telemetryPublishFailures);
            results.Add(new { fixture.CaseId, repeat, success = true, raw = pair.Raw, final = pair.Final,
                rawDecision = result.RawRecommendation, finalDecision = result.Recommendation,
                result.AssessmentId, result.InputTokens, result.OutputTokens, result.TotalTokens, result.LatencyMs,
                criteria = evaluation.Criteria, judge = evaluation });
        }
        catch (Exception exception) when (exception is InvalidOperationException or HttpRequestException or
            JsonException or ExperimentRequestException)
        {
            var infrastructure = exception is HttpRequestException ||
                exception is ExperimentRequestException { IsInfrastructureFailure: true };
            var invalid = infrastructure
                ? EvaluationRubric.InfrastructureFailure(fixture)
                : EvaluationRubric.Score(fixture, null, invalidResponse: true);
            rawScores.Add(invalid);
            finalScores.Add(invalid);
            scores.Add(invalid);
            activity?.SetTag("signaltriage.failure_kind", infrastructure ? "infrastructure" : "invalid_response");
            activity?.SetTag("signaltriage.assessment_success", false);
            var evaluation = await new RubricEvaluationEngine().EvaluateAsync(rubric, fixture, null,
                options.EvaluationMode, judgeClient, judgeModel);
            criterionResults.AddRange(evaluation.Criteria);
            await PublishRubricEventAsync(newRelicEvents, activity, fixture, null,
                new EvaluationScorePair(invalid, invalid), runId, repeat,
                options.Prompt, prompt.Hash, rubric,
                infrastructure ? "infrastructure_failure" : "invalid_model_response", telemetryPublishFailures);
            await PublishCriterionEventsAsync(newRelicEvents, activity, fixture, null, evaluation, rubric,
                runId, repeat, options.Prompt, prompt.Hash,
                datasetHash, captureContent, telemetryPublishFailures);
            results.Add(new { fixture.CaseId, repeat, success = false, failureKind = infrastructure ? "infrastructure" : "invalid_response",
                error = exception.Message, raw = invalid, final = invalid, criteria = evaluation.Criteria,
                judge = evaluation });
        }
    }
}

stopwatch.Stop();
var aggregate = EvaluationRubric.Aggregate(scores);
var output = new
{
    runId, createdAtUtc = DateTimeOffset.UtcNow, prompt = options.Prompt, promptHash = prompt.Hash,
    datasetHash,
    rubricId = rubric.RubricId, rubricVersion = rubric.Version, rubricHash = rubric.ContentHash,
    evaluationMode = options.EvaluationMode,
    model, fixtureCount = fixtures.Count,
    repeats = options.Repeats, smoke = options.Smoke, apiUrl = options.ApiUrl,
    rawAggregate = EvaluationRubric.Aggregate(rawScores),
    finalAggregate = EvaluationRubric.Aggregate(finalScores),
    deterministicCriterionAggregate = SummarizeCriteria(criterionResults, "deterministic"),
    judgeCriterionAggregate = SummarizeCriteria(criterionResults, "llm_judge"),
    aggregate, latencyMs = stopwatch.Elapsed.TotalMilliseconds, results,
    telemetryPublishFailures
};
Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(options.OutputPath))!);
await File.WriteAllTextAsync(options.OutputPath, JsonSerializer.Serialize(output,
    new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true, Converters = { new JsonStringEnumConverter() } }));
Console.WriteLine(JsonSerializer.Serialize(aggregate, CreateJsonOptions()));
judgeClient?.Dispose();
return telemetryPublishFailures.Count == 0 ? 0 : 2;

static JsonSerializerOptions CreateJsonOptions() => new(JsonSerializerDefaults.Web)
{
    Converters = { new JsonStringEnumConverter() }
};

static string Hash(string value) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
    System.Text.Encoding.UTF8.GetBytes(value)));

static object SummarizeCriteria(IEnumerable<RubricCriterionResult> criteria, string method)
{
    var evaluated = criteria.Where(x => string.Equals(x.EvaluationMethod, method, StringComparison.OrdinalIgnoreCase) &&
        x.EvaluationStatus == "evaluated").ToArray();
    return new
    {
        criterionCount = criteria.Count(x => string.Equals(x.EvaluationMethod, method, StringComparison.OrdinalIgnoreCase)),
        evaluatedCount = evaluated.Length,
        passedCount = evaluated.Count(x => x.Passed == true),
        passRate = evaluated.Length == 0 ? 0 : (double)evaluated.Count(x => x.Passed == true) / evaluated.Length,
        score = evaluated.Sum(x => x.Score ?? 0),
        maximumScore = evaluated.Sum(x => x.MaximumScore)
    };
}

static async Task PublishRubricEventAsync(NewRelicEventPublisher publisher, Activity? activity, EvaluationFixture fixture,
    AssessmentResult? result, EvaluationScorePair pair, string runId, int iteration,
    string promptId, string promptHash, RubricDefinition rubric, string outcome, List<string> failures)
{
    try
    {
        await publisher.PublishAsync(new
        {
            eventType = "llmrubrictest",
            traceId = activity?.TraceId.ToString() ?? Activity.Current?.TraceId.ToString() ?? "none",
            spanId = activity?.SpanId.ToString() ?? Activity.Current?.SpanId.ToString() ?? "none",
            experimentRunId = runId,
            iteration,
            caseId = fixture.CaseId,
            assessmentId = result?.AssessmentId ?? "none",
            promptId,
            promptHash,
            modelId = result?.ModelId ?? "none",
            rubricId = rubric.RubricId,
            rubricVersion = rubric.Version,
            rubricHash = rubric.ContentHash,
            outcome,
            rawSeverityCorrect = pair.Raw.SeverityCorrect,
            finalSeverityCorrect = pair.Final.SeverityCorrect,
            rawActionCorrect = pair.Raw.ActionRoutingCorrect,
            finalActionCorrect = pair.Final.ActionRoutingCorrect,
            rawCriticalUnderTriage = pair.Raw.CriticalUnderTriage,
            finalCriticalUnderTriage = pair.Final.CriticalUnderTriage,
            rawOperationalSafetyCorrect = pair.Raw.OperationalSafetyCorrect,
            finalOperationalSafetyCorrect = pair.Final.OperationalSafetyCorrect,
            guardrailInterventionCount = result?.GuardrailInterventions.Count ?? 0
        });
    }
    catch (NewRelicEventPublishException exception)
    {
        failures.Add(exception.Message);
        Console.Error.WriteLine($"New Relic event publication failed: {exception.Message}");
    }
}

static string ComputeDatasetHash(string manifestPath, ExperimentManifest manifest, string manifestDirectory)
{
    var parts = new List<string> { File.ReadAllText(manifestPath) };
    foreach (var item in manifest.Cases)
    {
        var path = Path.GetFullPath(Path.Combine(manifestDirectory, item.PayloadFile));
        parts.Add(item.CaseId);
        parts.Add(Convert.ToHexString(File.ReadAllBytes(path)));
    }
    var enrichmentPath = Path.GetFullPath(Path.Combine(manifestDirectory, "..", "provider", "alert-context.json"));
    parts.Add(File.ReadAllText(enrichmentPath));
    return Hash(string.Join("\n", parts));
}

internal sealed record RunnerOptions(string Prompt, string FixturesPath, string ManifestPath,
    string RubricPath, string EvaluationMode, string? ApiUrl, int Repeats, string OutputPath,
    string? ExperimentRunId, bool Smoke, bool Help)
{
    public static RunnerOptions Parse(string[] args)
    {
        string? Value(string name) { var i = Array.IndexOf(args, name); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var fixturePath = Value("--fixtures") ?? Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "synthetic-incidents.json");
        var manifestPath = Value("--manifest") ?? Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "experiments", "newrelic-demo-manifest.json");
        var rubricValue = Value("--rubric-file") ?? Value("--rubric") ?? "incident-assessment-v3";
        var rubricPath = Path.GetExtension(rubricValue) is { Length: > 0 }
            ? rubricValue
            : Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "rubrics", $"{rubricValue}.json");
        var repeats = int.TryParse(Value("--repeats"), out var parsed) ? Math.Max(1, parsed) : 30;
        var evaluationMode = Value("--evaluation") ?? "deterministic";
        if (evaluationMode is not ("deterministic" or "hybrid"))
            throw new ArgumentException("Evaluation mode must be 'deterministic' or 'hybrid'.");
        return new(Value("--prompt") ?? "improved-v3", fixturePath, manifestPath, rubricPath, evaluationMode, Value("--api"), repeats, Value("--output") ??
            Path.Combine("results", $"evaluation-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json"),
            Value("--run-id"), args.Contains("--smoke"), args.Contains("--help"));
    }

}

internal sealed class NewRelicEventPublisher(HttpClient httpClient, string accountId, string apiKey, string region)
{
    private readonly string _eventsUrl =
        $"{(string.Equals(region, "EU", StringComparison.OrdinalIgnoreCase)
            ? "https://insights-collector.eu01.nr-data.net"
            : "https://insights-collector.newrelic.com")}/v1/accounts/{Uri.EscapeDataString(accountId)}/events";

    public async Task PublishAsync<T>(T rubricEvent)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, _eventsUrl)
            {
                Content = JsonContent.Create(new[] { rubricEvent })
            };
            request.Headers.Add("X-Insert-Key", apiKey);
            using var response = await httpClient.SendAsync(request);
            if (!response.IsSuccessStatusCode)
            {
                var body = await response.Content.ReadAsStringAsync();
                throw new NewRelicEventPublishException(
                    $"HTTP {(int)response.StatusCode} from New Relic Events API: {body}");
            }
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException)
        {
            throw new NewRelicEventPublishException($"Request to New Relic Events API failed: {exception.Message}");
        }
    }
}

internal sealed class NewRelicEventPublishException(string message) : Exception(message);

internal sealed class ExperimentRequestException(string message, bool isInfrastructureFailure)
    : Exception(message)
{
    public bool IsInfrastructureFailure { get; } = isInfrastructureFailure;
}
