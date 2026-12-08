using OpenTelemetry.Trace;
using SignalTriage.Core;

namespace SignalTriage.Runner;

public static class RunnerTelemetry
{
    public static TracerProviderBuilder Configure(TracerProviderBuilder builder) =>
        builder.AddSource("SignalTriage.Experiment", "SignalTriage.Judge", AssessmentService.ActivitySourceName);
}
