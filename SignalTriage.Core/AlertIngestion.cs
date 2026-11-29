using System.Text.Json;
using System.Text.Json.Serialization;

namespace SignalTriage.Core;

public sealed record NormalizedAlert(
    string Id,
    string Provider,
    string Name,
    AlertSeverity Severity,
    string Service,
    string Description,
    DateTimeOffset? StartedAtUtc = null,
    IReadOnlyDictionary<string, string>? Labels = null,
    string? SourceUrl = null,
    string? OriginalSeverity = null,
    string? State = null,
    string? TriggerEvent = null,
    DateTimeOffset? CreatedAtUtc = null,
    DateTimeOffset? UpdatedAtUtc = null,
    IReadOnlyList<string>? AffectedEntities = null,
    IReadOnlyList<string>? AffectedServices = null,
    IReadOnlyList<string>? AssignmentGroups = null,
    IReadOnlyList<string>? Conditions = null,
    IReadOnlyList<string>? Policies = null,
    IReadOnlyDictionary<string, string>? ProviderMetadata = null);

public interface IAlertNormalizer
{
    bool CanNormalize(string payload);
    NormalizedAlert Normalize(string payload);
}

public interface IAlertContextProvider
{
    Task<IncidentContext> EnrichAsync(NormalizedAlert alert, CancellationToken cancellationToken = default);
}

public sealed class GenericAlertNormalizer : IAlertNormalizer
{
    public bool CanNormalize(string payload) => !string.IsNullOrWhiteSpace(payload);

    public NormalizedAlert Normalize(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        var id = First(root, "externalAlertId", "id", "alertId", "incidentId", "uuid")
            ?? throw new FormatException("Alert id is required.");
        var service = First(root, "affectedService", "service", "serviceName", "entityName", "appName") ?? "unknown";
        var description = First(root, "description", "message", "error", "conditionName") ?? "Alert received.";
        var originalSeverity = First(root, "severity", "priority", "level") ??
            throw new FormatException("Alert severity is required and must be recognized.");
        var provider = First(root, "sourceProvider", "provider") ?? "generic";
        return new NormalizedAlert(id, provider, First(root, "name", "title", "alertName") ?? "Alert",
            ParseSeverity(originalSeverity), service, description,
            ParseDate(First(root, "startedAt", "createdAt", "timestamp")), ReadLabels(root),
            First(root, "sourceUrl", "url"), originalSeverity);
    }

    internal static string? First(JsonElement element, params string[] names)
    {
        foreach (var name in names)
        {
            if (TryFind(element, name, out var value) && value.ValueKind == JsonValueKind.String)
                return value.GetString();
            if (TryFind(element, name, out value) && value.ValueKind is JsonValueKind.Number)
                return value.ToString();
        }
        return null;
    }

    internal static bool TryFind(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
                if (TryFind(property.Value, name, out value)) return true;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                if (TryFind(item, name, out value)) return true;
        }
        value = default;
        return false;
    }

    internal static AlertSeverity ParseSeverity(string? value) =>
        value?.ToLowerInvariant() switch
        {
            "critical" or "fatal" or "sev0" or "sev1" => AlertSeverity.Critical,
            "high" or "warning" or "sev2" or "p1" => AlertSeverity.High,
            "medium" or "moderate" or "sev3" or "p2" => AlertSeverity.Medium,
            "low" or "info" or "informational" or "sev4" or "p3" => AlertSeverity.Low,
            _ => throw new FormatException($"Unknown alert severity '{value}'.")
        };

    internal static DateTimeOffset? ParseDate(string? value) =>
        DateTimeOffset.TryParse(value, out var date) ? date : null;

    internal static IReadOnlyDictionary<string, string> ReadLabels(JsonElement root)
    {
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (TryFind(root, "labels", out var value) && value.ValueKind == JsonValueKind.Object)
            foreach (var property in value.EnumerateObject())
                labels[property.Name] = property.Value.ToString();
        return labels;
    }
}

public sealed class NewRelicAlertNormalizer : IAlertNormalizer
{
    public bool CanNormalize(string payload) =>
        payload.Contains("newrelic", StringComparison.OrdinalIgnoreCase) ||
        payload.Contains("new_relic", StringComparison.OrdinalIgnoreCase) ||
        payload.Contains("nrql", StringComparison.OrdinalIgnoreCase);

    public NormalizedAlert Normalize(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var root = document.RootElement;
        var id = GenericAlertNormalizer.First(root, "issueId", "incidentId", "alertId", "id", "issue_id")
            ?? throw new FormatException("New Relic alert id is required.");
        var name = GenericAlertNormalizer.First(root, "conditionName", "policyName", "title", "name", "issueTitle") ?? "New Relic alert";
        var service = GenericAlertNormalizer.First(root, "entityName", "serviceName", "service", "applicationName", "appName") ?? "unknown";
        var description = GenericAlertNormalizer.First(root, "description", "message", "incidentMessage", "conditionName") ?? name;
        var originalSeverity = GenericAlertNormalizer.First(root, "priority", "severity", "level", "issueSeverity")
            ?? throw new FormatException("New Relic alert severity is required and must be recognized.");
        var severity = GenericAlertNormalizer.ParseSeverity(originalSeverity);
        var labels = GenericAlertNormalizer.ReadLabels(root).ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
        labels["provider"] = "newrelic";
        return new NormalizedAlert(id, "newrelic", name, severity, service, description,
            GenericAlertNormalizer.ParseDate(GenericAlertNormalizer.First(root, "openedAt", "startedAt", "createdAt", "timestamp")),
            labels, GenericAlertNormalizer.First(root, "url", "issueUrl", "permalink"),
            originalSeverity,
            GenericAlertNormalizer.First(root, "state", "status"),
            GenericAlertNormalizer.First(root, "triggerEvent", "event"),
            GenericAlertNormalizer.ParseDate(GenericAlertNormalizer.First(root, "createdAt")),
            GenericAlertNormalizer.ParseDate(GenericAlertNormalizer.First(root, "updatedAt")),
            ReadList(root, "entities", "affectedEntities"),
            ReadList(root, "services", "affectedServices"),
            ReadList(root, "assignmentGroups", "assignmentGroup"),
            ReadList(root, "conditions", "conditionName"),
            ReadList(root, "policies", "policyName"),
            labels);
    }

    private static IReadOnlyList<string> ReadList(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (!GenericAlertNormalizer.TryFind(root, name, out var value))
                continue;
            if (value.ValueKind == JsonValueKind.Array)
                return value.EnumerateArray().Select(item => item.ToString()).ToArray();
            if (value.ValueKind == JsonValueKind.String)
                return [value.GetString()!];
        }
        return [];
    }
}

public class JsonAlertContextProvider : IAlertContextProvider
{
    private readonly IReadOnlyDictionary<string, IncidentContext> contexts;

    public JsonAlertContextProvider(string path)
    {
        using var stream = File.OpenRead(path);
        contexts = JsonSerializer.Deserialize<Dictionary<string, IncidentContext>>(stream,
            new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                Converters = { new JsonStringEnumConverter() }
            }) ??
            new Dictionary<string, IncidentContext>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class LocalJsonAlertContextProvider : JsonAlertContextProvider
    {
        public LocalJsonAlertContextProvider(string path) : base(path) { }
    }

    public Task<IncidentContext> EnrichAsync(NormalizedAlert alert, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (contexts.TryGetValue(alert.Service, out var context))
            return Task.FromResult(context with { Id = alert.Id, AlertSeverity = alert.Severity, Error = alert.Description });
        return Task.FromResult(new IncidentContext(alert.Id, alert.Severity, alert.Service, alert.Description));
    }
}
