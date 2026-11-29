using SignalTriage.Core;
using System.Text.Json;

namespace SignalTriage.Tests;

public sealed class AlertIngestionTests
{
    [Fact]
    public void NewRelic_fixtures_are_normalized_deterministically()
    {
        var normalizer = new NewRelicAlertNormalizer();
        var directory = Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "provider");
        for (var i = 1; i <= 5; i++)
        {
            var payload = File.ReadAllText(Path.GetFullPath(Path.Combine(directory, $"newrelic-alert-{i}.json")));
            var first = normalizer.Normalize(payload);
            var second = normalizer.Normalize(payload);
            Assert.Equal(first.Id, second.Id);
            Assert.Equal(first.Name, second.Name);
            Assert.Equal(first.Severity, second.Severity);
            Assert.Equal(first.Service, second.Service);
            Assert.Equal(first.Description, second.Description);
            Assert.Equal(first.Labels, second.Labels);
            Assert.Equal("newrelic", first.Provider);
            Assert.NotEqual("unknown", first.Service);
        }
    }

    [Fact]
    public void Generic_normalizer_handles_provider_neutral_payload()
    {
        var alert = new GenericAlertNormalizer().Normalize(
            """{"id":"generic-1","name":"Queue depth","severity":"High","service":"fulfillment","description":"Queue is growing"}""");
        Assert.Equal("generic-1", alert.Id);
        Assert.Equal("generic", alert.Provider);
        Assert.Equal("Queue depth", alert.Name);
        Assert.Equal(AlertSeverity.High, alert.Severity);
        Assert.Equal("fulfillment", alert.Service);
        Assert.Equal("Queue is growing", alert.Description);
    }

    [Fact]
    public void Unknown_severity_is_rejected_instead_of_becoming_low()
    {
        var exception = Assert.Throws<FormatException>(() =>
            new GenericAlertNormalizer().Normalize(
                """{"id":"generic-unknown","severity":"sev99","service":"api","description":"unknown"}"""));
        Assert.Contains("Unknown alert severity", exception.Message);
    }

    [Fact]
    public async Task Json_context_provider_replaces_alert_identity_and_severity()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "provider", "alert-context.json"));
        var provider = new JsonAlertContextProvider(path);
        var context = await provider.EnrichAsync(new("nr-1", "newrelic", "x", AlertSeverity.Critical, "checkout", "gateway timeout"));
        Assert.Equal("nr-1", context.Id);
        Assert.Equal(AlertSeverity.Critical, context.AlertSeverity);
        Assert.Equal("gateway timeout", context.Error);
        Assert.Contains("payments", context.Dependencies!);
    }
}
