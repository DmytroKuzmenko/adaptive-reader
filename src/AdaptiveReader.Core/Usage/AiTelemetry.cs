using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace AdaptiveReader.Core.Usage;

/// <summary>
/// Traces and metrics of the AI features (DECISIONS D16), using only <c>System.Diagnostics</c>; the host decides
/// whether anything listens. Model-call spans with GenAI semantic conventions come from the chat client itself.
/// </summary>
public static class AiTelemetry
{
    public const string Name = "AdaptiveReader.AI";

    public static readonly ActivitySource Source = new(Name);

    private static readonly Meter Meter = new(Name);

    /// <summary>Explanation requests by outcome: <c>generated</c>, <c>cached</c>, or <c>failed</c>.</summary>
    public static readonly Counter<long> ExplanationRequests =
        Meter.CreateCounter<long>("adaptive_reader.explanation.requests", unit: "{request}");

    public static readonly Counter<long> Tokens =
        Meter.CreateCounter<long>("adaptive_reader.ai.tokens", unit: "{token}");

    public static readonly Counter<double> EstimatedCost =
        Meter.CreateCounter<double>("adaptive_reader.ai.estimated_cost", unit: "USD");

    public static readonly Histogram<double> ProviderLatency =
        Meter.CreateHistogram<double>("adaptive_reader.ai.provider_latency", unit: "ms");
}
