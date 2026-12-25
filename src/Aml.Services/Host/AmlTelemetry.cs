using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Aml.Services.Host;

public static class AmlTelemetry
{
    public const string Name = "Aml";

    public static readonly ActivitySource Source = new(Name);

    internal static readonly Meter Meter = new(Name);
}
