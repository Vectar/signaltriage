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
    public bool CanNormalize(string payload)
    {
        try
        {
            using var document = JsonDocument.Parse(payload);
            return Values(document.RootElement).Any(root =>
                string.Equals(DirectFirst(root, "source", "provider", "sourceProvider"),
                    "newrelic", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(DirectFirst(root, "source", "provider", "sourceProvider"),
                    "new_relic", StringComparison.OrdinalIgnoreCase));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public NormalizedAlert Normalize(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        var roots = Values(document.RootElement).ToArray();
        var id = First(roots, "issueId", "incidentId", "alertId", "id", "issue_id")
            ?? throw new FormatException("New Relic alert id is required.");
        var name = First(roots, "title", "conditionName", "policyName", "name", "issueTitle") ?? "New Relic alert";
        var descriptions = ReadList(roots, "descriptions", "description", "message", "incidentMessage");
        var description = descriptions.FirstOrDefault() ?? First(roots, "conditionName") ?? name;
        var service = First(roots, "entityName", "serviceName", "service", "applicationName", "appName")
            ?? ReadList(roots, "affectedEntities").FirstOrDefault() ?? "unknown";
        var originalSeverity = First(roots, "alertSeverity", "priority", "severity", "level", "issueSeverity")
            ?? throw new FormatException("New Relic alert severity is required and must be recognized.");
        var severity = GenericAlertNormalizer.ParseSeverity(originalSeverity);
        var labels = ReadLabels(roots);
        labels["provider"] = "newrelic";
        var tags = ReadList(roots, "tags");
        if (tags.Count > 0)
        {
            labels["tags"] = string.Join(",", tags);
            for (var index = 0; index < tags.Count; index++)
                labels[$"tag.{index}"] = tags[index];
        }
        var metadata = ReadMetadata(roots);
        return new NormalizedAlert(id, "newrelic", name, severity, service, description,
            GenericAlertNormalizer.ParseDate(First(roots, "openedAt", "startedAt", "createdAt", "timestamp")),
            labels, First(roots, "issueUrl", "url", "permalink"),
            originalSeverity,
            First(roots, "state", "status"),
            First(roots, "triggerEvent", "event"),
            GenericAlertNormalizer.ParseDate(First(roots, "createdAt")),
            GenericAlertNormalizer.ParseDate(First(roots, "updatedAt")),
            ReadList(roots, "affectedEntities", "entities"),
            ReadList(roots, "affectedServices", "services"),
            ReadList(roots, "assignmentGroups", "assignmentGroup"),
            ReadList(roots, "conditions", "conditionName"),
            ReadList(roots, "policies", "policyName"),
            metadata);
    }

    private static IEnumerable<JsonElement> Values(JsonElement root)
    {
        yield return root;
        // Older fixtures wrapped the notification in one of these documented envelopes.
        foreach (var envelope in new[] { "data", "issue" })
        {
            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty(envelope, out var value) && value.ValueKind == JsonValueKind.Object)
                yield return value;
        }
    }

    private static string? First(IEnumerable<JsonElement> roots, params string[] names) =>
        roots.Select(root => DirectFirst(root, names))
            .FirstOrDefault(value => value is not null);

    private static string? DirectFirst(JsonElement root, params string[] names)
    {
        if (root.ValueKind != JsonValueKind.Object)
            return null;
        foreach (var name in names)
            foreach (var property in root.EnumerateObject())
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase) &&
                    property.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                    return property.Value.ToString();
        return null;
    }

    private static IReadOnlyList<string> ReadList(IEnumerable<JsonElement> roots, params string[] names)
    {
        foreach (var root in roots)
            foreach (var name in names)
                if (root.ValueKind == JsonValueKind.Object &&
                    root.EnumerateObject().FirstOrDefault(property =>
                        string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) is var property &&
                    property.Value.ValueKind != JsonValueKind.Undefined)
                {
                    var value = property.Value;
                    if (value.ValueKind == JsonValueKind.Array)
                        return value.EnumerateArray().Select(item =>
                            item.ValueKind == JsonValueKind.Object &&
                            item.TryGetProperty("value", out var itemValue)
                                ? itemValue.ToString() : item.ToString()).Where(x => x.Length > 0).ToArray();
                    if (value.ValueKind == JsonValueKind.String)
                        return [value.GetString()!];
                }
        return [];
    }

    private static Dictionary<string, string> ReadLabels(IEnumerable<JsonElement> roots)
    {
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            JsonElement value = default;
            if (root.ValueKind == JsonValueKind.Object)
                foreach (var property in root.EnumerateObject())
                    if (string.Equals(property.Name, "labels", StringComparison.OrdinalIgnoreCase))
                    {
                        value = property.Value;
                        break;
                    }
            if (value.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in value.EnumerateObject())
                    labels[property.Name] = property.Value.ToString();
            }
        }
        return labels;
    }

    private static IReadOnlyDictionary<string, string> ReadMetadata(IEnumerable<JsonElement> roots)
    {
        var metadata = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in new[] { "source", "schemaVersion", "accountId", "openIncidents", "totalIncidents" })
            if (First(roots, name) is { } value)
                metadata[name] = value;
        return metadata;
    }
}

public class JsonAlertContextProvider : IAlertContextProvider
{
    private readonly IReadOnlyDictionary<string, IncidentContext> contexts;
    private readonly IReadOnlyDictionary<string, IncidentContext> serviceContexts;
    private readonly IReadOnlyDictionary<string, IncidentContext> incidentContexts;

    public JsonAlertContextProvider(string path)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true,
            Converters = { new JsonStringEnumConverter() }
        };
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        var all = JsonSerializer.Deserialize<Dictionary<string, IncidentContext>>(root.GetRawText(), options) ??
            new Dictionary<string, IncidentContext>(StringComparer.OrdinalIgnoreCase);
        contexts = all;
        serviceContexts = ReadSection(root, "services", options) ??
            all.Where(pair => !pair.Key.Contains(':') && !pair.Key.Contains('/'))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        incidentContexts = ReadSection(root, "incidents", options) ??
            all.Where(pair => pair.Key.Contains(':') || pair.Key.Contains('/'))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
    }

    private static IReadOnlyDictionary<string, IncidentContext>? ReadSection(
        JsonElement root, string name, JsonSerializerOptions options) =>
        root.TryGetProperty(name, out var section) && section.ValueKind == JsonValueKind.Object
            ? JsonSerializer.Deserialize<Dictionary<string, IncidentContext>>(section.GetRawText(), options)
            : null;

    public sealed class LocalJsonAlertContextProvider : JsonAlertContextProvider
    {
        public LocalJsonAlertContextProvider(string path) : base(path) { }
    }

    public Task<IncidentContext> EnrichAsync(NormalizedAlert alert, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var providerId = $"{alert.Provider}:{alert.Id}";
        if (incidentContexts.TryGetValue(providerId, out var context) ||
            incidentContexts.TryGetValue($"{alert.Provider}/{alert.Id}", out context) ||
            incidentContexts.TryGetValue(alert.Id, out context) ||
            serviceContexts.TryGetValue(alert.Service, out context) ||
            contexts.TryGetValue(alert.Service, out context))
            return Task.FromResult(context with { Id = alert.Id, AlertSeverity = alert.Severity, Error = alert.Description });
        return Task.FromResult(new IncidentContext(alert.Id, alert.Severity, alert.Service, alert.Description));
    }
}
