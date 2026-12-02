namespace Inventory.Client.Services;

/// <summary>
/// Per-reader lifetime for a detail request. Opening another letter, returning to
/// the list, changing folders or disposing cancels the previous HTTP request and
/// prevents its late results from changing the current reader.
/// </summary>
public sealed class LetterDetailLoad : IDisposable
{
    private CancellationTokenSource? _request;
    private bool _disposed;
    public LoadProgress Progress { get; }
    public bool IsLoading { get; private set; }
    public bool IsDisposed => _disposed;
    public int? LetterId { get; private set; }

    public static async Task<T> OptionalAsync<T>(Func<Task<T>> read, T fallback, CancellationToken token)
    {
        try
        {
            token.ThrowIfCancellationRequested();
            var value = await read();
            token.ThrowIfCancellationRequested();
            return value is null ? fallback : value;
        }
        catch when (!token.IsCancellationRequested) { return fallback; }
    }

    public LetterDetailLoad(Func<Task> changed) => Progress = new LoadProgress(changed);

    public CancellationToken Begin(int letterId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Cancel();
        _request = new CancellationTokenSource();
        LetterId = letterId;
        IsLoading = true;
        Progress.Start();
        return _request.Token;
    }

    public bool IsCurrent(CancellationToken token) =>
        !_disposed && _request is not null && !token.IsCancellationRequested && token == _request.Token;

    public async Task CompleteAsync(CancellationToken token)
    {
        if (!IsCurrent(token)) return;
        IsLoading = false;
        await Progress.FinishAsync();
    }

    public void Fail(CancellationToken token)
    {
        if (IsCurrent(token)) Cancel();
    }

    public void Cancel()
    {
        _request?.Cancel();
        _request?.Dispose();
        _request = null;
        LetterId = null;
        IsLoading = false;
        Progress.Reset();
    }

    public void Dispose()
    {
        _disposed = true;
        Cancel();
        Progress.Dispose();
    }
}
