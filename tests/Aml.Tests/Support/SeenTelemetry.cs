using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Aml.Services.Host;

namespace Aml.Tests;

public sealed class FlowMeasurements : IDisposable
{
    private static readonly AsyncLocal<FlowMeasurements[]?> Current = new();
    private readonly MeterListener _listener = new();
    private readonly ConcurrentQueue<(long Value, Dictionary<string, object?> Tags)> _seen = new();

    public FlowMeasurements(string instrument)
    {
        Current.Value = [.. Current.Value ?? [], this];
        _listener.InstrumentPublished = (i, l) => { if (i.Meter.Name == AmlTelemetry.Name && i.Name == instrument) l.EnableMeasurementEvents(i); };
        _listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            if (Current.Value?.Contains(this) != true) return;
            var copy = new Dictionary<string, object?>();
            foreach (var t in tags) copy[t.Key] = t.Value;
            _seen.Enqueue((value, copy));
        });
        _listener.Start();
    }

    public IReadOnlyList<(long Value, Dictionary<string, object?> Tags)> Seen => [.. _seen];

    public void Dispose() => _listener.Dispose();
}

public sealed class StoppedActivities : IDisposable
{
    private readonly ActivityListener _listener;
    private readonly ConcurrentQueue<Activity> _seen = new();

    public StoppedActivities(string? source, Func<Activity, bool>? keep = null)
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = s => source is null || s.Name == source,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => { if (keep?.Invoke(a) != false) _seen.Enqueue(a); },
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public IReadOnlyList<Activity> Seen => [.. _seen];

    public int Count => _seen.Count;

    public void Dispose() => _listener.Dispose();
}
