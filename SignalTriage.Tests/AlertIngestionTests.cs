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
        var expected = new[]
        {
            ("nr-001", "checkout", new[] { "checkout-api" }, new[] { "checkout", "checkout-db" }, new[] { "payments-on-call" }, "team:payments,tier:critical"),
            ("nr-002", "catalog", Array.Empty<string>(), new[] { "catalog", "catalog-cache" }, new[] { "catalog-on-call" }, "team:catalog,priority:p2"),
            ("nr-003", "identity", new[] { "identity-web" }, new[] { "identity", "identity-api", "identity-db" }, new[] { "iam-on-call", "security-on-call" }, "team:identity"),
            ("nr-004", "reports", new[] { "reports-worker" }, new[] { "reports", "warehouse" }, new[] { "reporting-on-call" }, "team:reporting,impact:degraded"),
            ("nr-005", "search", new[] { "search-api" }, new[] { "search", "search-index" }, new[] { "search-on-call" }, "team:search")
        };

        for (var i = 1; i <= 5; i++)
        {
            var payload = File.ReadAllText(Path.GetFullPath(Path.Combine(directory, $"newrelic-alert-{i}.json")));
            var first = normalizer.Normalize(payload);
            var second = normalizer.Normalize(payload);
            var fixture = expected[i - 1];
            Assert.Equal(first.Id, second.Id);
            Assert.Equal(first.Name, second.Name);
            Assert.Equal(first.Severity, second.Severity);
            Assert.Equal(first.Service, second.Service);
            Assert.Equal(first.Description, second.Description);
            Assert.Equal(first.Labels, second.Labels);
            Assert.Equal(fixture.Item1, first.Id);
            Assert.Equal(fixture.Item2, first.Service);
            Assert.Equal(fixture.Item3, first.AffectedEntities);
            Assert.Equal(fixture.Item4, first.AffectedServices);
            Assert.Equal(fixture.Item5, first.AssignmentGroups);
            Assert.Equal(fixture.Item6, first.Labels!["tags"]);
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
    public void NewRelic_custom_notification_fields_are_preserved()
    {
        var payload = File.ReadAllText(Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "provider", "newrelic-alert-1.json")));
        var alert = new NewRelicAlertNormalizer().Normalize(payload);

        Assert.Equal("nr-001", alert.Id);
        Assert.Equal("checkout", alert.Service);
        Assert.Equal(AlertSeverity.Critical, alert.Severity);
        Assert.Equal("open", alert.State);
        Assert.Equal("threshold", alert.TriggerEvent);
        Assert.Equal(["checkout-api"], alert.AffectedEntities);
        Assert.Equal(["checkout", "checkout-db"], alert.AffectedServices);
        Assert.Equal(["payments-on-call"], alert.AssignmentGroups);
        Assert.Equal(["error rate > 5%"], alert.Conditions);
        Assert.Equal(["Checkout policy"], alert.Policies);
        Assert.Equal("https://one.newrelic.com/incident/nr-001", alert.SourceUrl);
        Assert.Equal("12345", alert.ProviderMetadata!["accountId"]);
        Assert.Equal("2", alert.ProviderMetadata["openIncidents"]);
        Assert.Equal("4", alert.ProviderMetadata["totalIncidents"]);
        Assert.Equal("team:payments,tier:critical", alert.Labels!["tags"]);
    }

    [Fact]
    public void NewRelic_detection_does_not_discover_nested_unrelated_values()
    {
        var normalizer = new NewRelicAlertNormalizer();
        Assert.False(normalizer.CanNormalize("""{"metadata":{"provider":"newrelic"},"issueId":"nr-006"}"""));
        Assert.True(normalizer.CanNormalize("""{"source":"newrelic","issueId":"nr-006","alertSeverity":"low"}"""));
    }

    [Fact]
    public void NewRelic_legacy_simplified_fields_remain_supported()
    {
        var alert = new NewRelicAlertNormalizer().Normalize(
            """{"provider":"newrelic","incidentId":"legacy-1","title":"Legacy alert","severity":"high","serviceName":"orders","affectedEntities":["orders-api"],"affectedServices":["orders"],"assignmentGroup":"orders-on-call","tags":["team:orders"]}""");

        Assert.Equal("legacy-1", alert.Id);
        Assert.Equal("orders", alert.Service);
        Assert.Equal(["orders-api"], alert.AffectedEntities);
        Assert.Equal(["orders"], alert.AffectedServices);
        Assert.Equal(["orders-on-call"], alert.AssignmentGroups);
        Assert.Equal("team:orders", alert.Labels!["tags"]);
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

    [Fact]
    public async Task Json_context_provider_preserves_normalized_service_without_context()
    {
        var path = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "fixtures", "provider", "alert-context.json"));
        var provider = new JsonAlertContextProvider(path);
        var context = await provider.EnrichAsync(new("unmapped", "generic", "Unmapped service", AlertSeverity.Low, "new-service", "alert"));

        Assert.Equal("new-service", context.Service);
    }
}
