using System.Text.Json;
using System.Text.Json.Serialization;

namespace SignalTriage.Core;

public sealed record WebhookAuditEvent(
    string Event,
    DateTimeOffset TimestampUtc,
    string Provider,
    string ExternalAlertId,
    string? RawPayload,
    NormalizedAlert? NormalizedAlert = null,
    string? Error = null);

public sealed class JsonlWebhookAuditLog(string path, bool captureContent = false)
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly SemaphoreSlim gate = new(1, 1);

    public async Task WriteAsync(WebhookAuditEvent auditEvent, CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);
        var line = JsonSerializer.Serialize(captureContent ? auditEvent : auditEvent with
        {
            RawPayload = null,
            NormalizedAlert = null,
            Error = auditEvent.Error is null ? null : "Alert rejected; details omitted because content capture is disabled."
        }, Options) + Environment.NewLine;
        await gate.WaitAsync(cancellationToken);
        try
        {
            await File.AppendAllTextAsync(path, line, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }
}
