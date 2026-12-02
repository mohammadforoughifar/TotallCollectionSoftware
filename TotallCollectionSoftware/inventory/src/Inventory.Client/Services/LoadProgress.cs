namespace Inventory.Client.Services;

/// <summary>
/// Estimated loading progress, capped at 92 until the real operation completes.
/// A generation guard prevents an old completion/tick from clearing a newer load.
/// </summary>
public sealed class LoadProgress : IDisposable
{
    private const int Ceiling = 92;
    private readonly Func<Task> _changed;
    private CancellationTokenSource? _cts;
    private int _generation;
    private bool _disposed;

    public LoadProgress(Func<Task> changed) => _changed = changed;
    public int Value { get; private set; }
    public bool IsActive => Value > 0;

    public void Start()
    {
        if (_disposed) return;
        Reset();
        _cts = new CancellationTokenSource();
        Value = 7;
        _ = NotifyAsync();
        _ = TickAsync(_generation, _cts.Token);
    }

    private async Task NotifyAsync()
    {
        if (_disposed) return;
        try { await _changed(); }
        catch { /* Loading indicators must not fail a disposed/closed reader. */ }
    }

    private async Task TickAsync(int generation, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && Value < Ceiling)
            {
                await Task.Delay(110, ct);
                if (_disposed || generation != _generation || ct.IsCancellationRequested) return;
                Value += Value < 40 ? 6 : Value < 65 ? 3 : Value < 85 ? 2 : 1;
                if (Value > Ceiling) Value = Ceiling;
                await NotifyAsync();
            }
        }
        catch (OperationCanceledException) { }
        catch { /* A progress timer is never a fatal application error. */ }
    }

    public async Task FinishAsync()
    {
        if (_disposed) return;
        var generation = _generation;
        _cts?.Cancel();
        Value = 100;
        await NotifyAsync();
        await Task.Delay(260);
        if (_disposed || generation != _generation) return;
        Value = 0;
        await NotifyAsync();
    }

    public void Reset()
    {
        _generation++;
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        Value = 0;
    }

    public void Dispose()
    {
        _disposed = true;
        Reset();
    }
}
