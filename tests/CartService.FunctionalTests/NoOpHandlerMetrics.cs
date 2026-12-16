using migApp.Shared.Telemetry;

namespace CartService.FunctionalTests;

internal sealed class NoOpHandlerMetrics : IHandlerMetrics
{
    public void RecordHandlerError(string handlerName, string kind)
    {
    }

    public void RecordHandlerDuration(
        double durationMs,
        string handlerName,
        string kind)
    {
    }
}