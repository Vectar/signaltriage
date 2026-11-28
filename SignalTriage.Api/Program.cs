using Microsoft.Extensions.AI;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using SignalTriage.Core;

var builder = WebApplication.CreateBuilder(args);
builder.Services.ConfigureHttpJsonOptions(options =>
    options.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddSingleton<PromptRegistry>();
builder.Services.AddHttpClient();
builder.Services.AddSingleton<IAssessmentAuditLog>(_ =>
    new JsonlAssessmentAuditLog(builder.Configuration["Audit:Path"] ??
        Path.Combine(builder.Environment.ContentRootPath, "..", "results", "assessment-audit.jsonl")));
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
    builder.Services.AddSingleton<IIncidentAssessor, AssessmentService>();
}

var app = builder.Build();
app.MapGet("/", () => Results.Ok(new { name = "SignalTriage", docs = "/openapi/v1.json", configured = !string.IsNullOrWhiteSpace(endpoint) }));
app.MapGet("/openapi/v1.json", () => Results.Json(new
{
    openapi = "3.0.3",
    info = new { title = "SignalTriage API", version = "1.0" },
    paths = new { incidents_assess = new { post = new { summary = "Assess a synthetic incident" } } }
}));
app.MapPost("/incidents/assess", async (IncidentContext incident, HttpContext httpContext,
    string? prompt, CancellationToken cancellationToken) =>
{
    var assessor = httpContext.RequestServices.GetService<IIncidentAssessor>();
    if (assessor is null)
        return Results.Problem("AI is not configured. Set Ai__Endpoint, Ai__ApiKey, and optionally Ai__Model.",
            statusCode: StatusCodes.Status503ServiceUnavailable);
    try
    {
        return Results.Ok(await assessor.AssessAsync(incident, prompt ?? "improved-v1", cancellationToken));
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
app.Run();

public partial class Program;
