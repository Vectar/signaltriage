namespace SignalTriage.Core;

public static class EnvironmentConfiguration
{
    public static void LoadPersistedVariables()
    {
        if (!OperatingSystem.IsWindows())
            return;

        foreach (var name in new[]
        {
            "Ai__Endpoint", "Ai__ApiKey", "Ai__Model",
            "Judge__Endpoint", "Judge__ApiKey", "Judge__Model",
            "NewRelic__ApiKey", "NewRelic__Region", "NewRelic__AccountId",
            "OTEL_SERVICE_NAME", "OTEL_EXPORTER_OTLP_ENDPOINT",
            "OTEL_EXPORTER_OTLP_HEADERS", "OTEL_EXPORTER_OTLP_PROTOCOL",
            "OTEL_TRACES_EXPORTER", "OTEL_METRICS_EXPORTER", "OTEL_LOGS_EXPORTER",
            "SignalTriage__CaptureContent"
        })
        {
            if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name)))
                continue;

            var persisted = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User);
            if (!string.IsNullOrWhiteSpace(persisted))
                Environment.SetEnvironmentVariable(name, persisted);
        }
    }
}
