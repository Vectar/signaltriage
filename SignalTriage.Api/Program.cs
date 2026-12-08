using System.Text.Json;
using Microsoft.Extensions.AI;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using SignalTriage.Core;

EnvironmentConfiguration.LoadPersistedVariables();
var builder = WebApplication.CreateBuilder(args);
var captureContent = bool.Parse(builder.Configuration["SignalTriage:CaptureContent"] ?? "false");
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddSingleton(new PromptRegistry(
    Path.Combine(builder.Environment.ContentRootPath, "..", "prompts")));
builder.Services.AddHttpClient();
builder.Services.AddSingleton<IAssessmentAuditLog>(_ =>
    new JsonlAssessmentAuditLog(builder.Configuration["Audit:Path"] ??
        Path.Combine(builder.Environment.ContentRootPath, "..", "results", "assessment-audit.jsonl")));
builder.Services.AddSingleton<JsonlWebhookAuditLog>(_ =>
    new JsonlWebhookAuditLog(builder.Configuration["WebhookAudit:Path"] ??
        Path.Combine(builder.Environment.ContentRootPath, "..", "results", "webhook-audit.jsonl"), captureContent));
builder.Services.AddSingleton<NewRelicAlertNormalizer>();
builder.Services.AddSingleton<GenericAlertNormalizer>();
builder.Services.AddSingleton<IAlertContextProvider>(_ =>
    new JsonAlertContextProvider(Path.Combine(builder.Environment.ContentRootPath, "..",
        "fixtures", "provider", "alert-context.json")));
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService(builder.Configuration["OTEL_SERVICE_NAME"] ?? "signaltriage"))
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddSource(AssessmentService.ActivitySourceName)
        .AddOtlpExporter())
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddMeter(AssessmentService.MeterName)
        .AddOtlpExporter());

var endpoint = builder.Configuration["Ai:Endpoint"];
var apiKey = builder.Configuration["Ai:ApiKey"];
var model = builder.Configuration["Ai:Model"] ?? "gpt-4o-mini";
if (!string.IsNullOrWhiteSpace(endpoint) && !string.IsNullOrWhiteSpace(apiKey))
{
    builder.Services.AddSingleton<IChatClient>(sp =>
        new OpenAiCompatibleChatClient(sp.GetRequiredService<IHttpClientFactory>().CreateClient(),
            endpoint, apiKey, model));
    builder.Services.AddSingleton(sp => new AssessmentService(
        sp.GetRequiredService<IChatClient>(), sp.GetRequiredService<PromptRegistry>(),
        sp.GetRequiredService<IAssessmentAuditLog>(), captureContent));
    builder.Services.AddSingleton<IIncidentAssessor>(sp => sp.GetRequiredService<AssessmentService>());
    builder.Services.AddSingleton<IAlertAssessor>(sp => sp.GetRequiredService<AssessmentService>());
}

var app = builder.Build();
app.MapGet("/", () => Results.Ok(new { name = "SignalTriage", docs = "/openapi/v1.json", configured = !string.IsNullOrWhiteSpace(endpoint) }));
app.MapOpenApi();
app.MapPost("/incidents/assess", async (IncidentContext incident, HttpContext httpContext,
    string? prompt, CancellationToken cancellationToken) =>
{
    var assessor = httpContext.RequestServices.GetService<IIncidentAssessor>();
    if (assessor is null)
        return Results.Problem("AI is not configured. Set Ai__Endpoint, Ai__ApiKey, and optionally Ai__Model.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    try
    {
        return Results.Ok(await assessor.AssessAsync(incident, prompt ?? "improved-v1",
            cancellationToken, new AssessmentExecutionContext(Guid.NewGuid().ToString("N"))));
    }
    catch (ArgumentException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
    catch (InvalidOperationException exception)
    {
        return Results.UnprocessableEntity(new { error = exception.Message });
    }
});
app.MapPost("/webhooks/{provider}", async (
    string provider,
    HttpRequest request,
    HttpContext httpContext,
    JsonlWebhookAuditLog webhookAudit,
    IAlertContextProvider contextProvider,
    string? prompt,
    string? runId,
    int? iteration,
    CancellationToken cancellationToken) =>
{
    using var reader = new StreamReader(request.Body);
    var payload = await reader.ReadToEndAsync(cancellationToken);
    if (string.IsNullOrWhiteSpace(payload))
        return Results.BadRequest(new { error = "Webhook payload is required." });

    IAlertNormalizer? normalizer = provider.ToLowerInvariant() switch
    {
        "newrelic" or "new-relic" => httpContext.RequestServices.GetRequiredService<NewRelicAlertNormalizer>(),
        "generic" => httpContext.RequestServices.GetRequiredService<GenericAlertNormalizer>(),
        _ => null
    };
    if (normalizer is null)
        return Results.NotFound(new { error = $"Unsupported alert provider '{provider}'." });

    try
    {
        var normalized = normalizer.Normalize(payload);
        await webhookAudit.WriteAsync(new("alert.normalized", DateTimeOffset.UtcNow,
            normalized.Provider, normalized.Id, payload, normalized), cancellationToken);
        var incident = await contextProvider.EnrichAsync(normalized, cancellationToken);
        var assessor = httpContext.RequestServices.GetService<IAlertAssessor>();
        if (assessor is null)
            return Results.Problem("AI is not configured.", statusCode: StatusCodes.Status503ServiceUnavailable);
        var result = await assessor.AssessAsync(new AlertAssessmentContext(normalized, incident),
            prompt ?? "improved-v2", cancellationToken,
            new AssessmentExecutionContext(Guid.NewGuid().ToString("N"), runId, iteration));
        return Results.Ok(new { alert = normalized, enrichment = incident, assessment = result });
    }
    catch (JsonException exception)
    {
        await webhookAudit.WriteAsync(new("alert.rejected", DateTimeOffset.UtcNow,
            provider, "unknown", payload, Error: exception.Message), cancellationToken);
        return Results.BadRequest(new { error = "Webhook payload must be valid JSON." });
    }
    catch (FormatException exception)
    {
        await webhookAudit.WriteAsync(new("alert.rejected", DateTimeOffset.UtcNow,
            provider, "unknown", payload, Error: exception.Message), cancellationToken);
        return Results.UnprocessableEntity(new { error = exception.Message });
    }
});
app.Run();

public partial class Program;
