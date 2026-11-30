namespace TankFlow.API.Services;

/// <summary>Permite chamadas simultâneas, mas reserva acesso exclusivo durante backups e restaurações.</summary>
public sealed class RestoreGate
{
    private readonly SemaphoreSlim _turnstile = new(1, 1);
    private readonly SemaphoreSlim _readerMutex = new(1, 1);
    private readonly SemaphoreSlim _room = new(1, 1);
    private int _readers;
    private volatile bool _unavailable;

    public bool Unavailable => _unavailable;
    public void MarkUnavailable() => _unavailable = true;

    public async Task<IDisposable> EnterReadAsync(CancellationToken token)
    {
        await _turnstile.WaitAsync(token);
        try
        {
            await _readerMutex.WaitAsync(token);
            try
            {
                if (_readers == 0) await _room.WaitAsync(token);
                _readers++;
            }
            finally { _readerMutex.Release(); }
        }
        finally { _turnstile.Release(); }
        return new Lease(this, false);
    }

    public async Task<IDisposable> EnterWriteAsync(CancellationToken token)
    {
        await _turnstile.WaitAsync(token);
        try { await _room.WaitAsync(token); }
        catch { _turnstile.Release(); throw; }
        return new Lease(this, true);
    }

    private void ExitRead()
    {
        _readerMutex.Wait();
        try { if (--_readers == 0) _room.Release(); }
        finally { _readerMutex.Release(); }
    }

    private sealed class Lease(RestoreGate owner, bool writer) : IDisposable
    {
        private int _disposed;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            if (writer) { owner._room.Release(); owner._turnstile.Release(); }
            else owner.ExitRead();
        }
    }
}
