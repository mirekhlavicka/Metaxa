using System.Diagnostics;

namespace Metaxa.Web.Services;

/// <summary>
/// The browser has one thread. Long loops call <see cref="YieldIfNeededAsync"/> now and then:
/// when ~40 ms have passed it gives the UI a chance to repaint (progress bar, buttons).
/// </summary>
public sealed class TimeSlicer(int intervalMs = 40)
{
    private readonly Stopwatch _sw = Stopwatch.StartNew();

    public bool Due => _sw.ElapsedMilliseconds >= intervalMs;

    public async ValueTask YieldIfNeededAsync(CancellationToken ct = default)
    {
        if (!Due) return;
        ct.ThrowIfCancellationRequested();
        await Task.Delay(1, ct);
        _sw.Restart();
    }
}
