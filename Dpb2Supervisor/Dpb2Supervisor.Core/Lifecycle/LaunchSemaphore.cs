namespace Dpb2Supervisor.Core.Lifecycle;

/// <summary>
/// Concurrency and stagger gate preventing simultaneous multi-client GGPK read storms and shader compile spikes.
/// </summary>
public sealed class LaunchSemaphore : IDisposable
{
    private readonly SemaphoreSlim _semaphore;
    private readonly TimeSpan _staggerDelay;
    private readonly object _timeLock = new();
    private DateTimeOffset _lastLaunchUtc = DateTimeOffset.MinValue;

    public int MaxConcurrentLaunches { get; }
    public TimeSpan StaggerDelay => _staggerDelay;

    public LaunchSemaphore(int maxConcurrentLaunches = 1, TimeSpan? staggerDelay = null)
    {
        if (maxConcurrentLaunches < 1)
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentLaunches), "Must be >= 1.");

        MaxConcurrentLaunches = maxConcurrentLaunches;
        _staggerDelay = staggerDelay ?? TimeSpan.FromSeconds(25);
        _semaphore = new SemaphoreSlim(maxConcurrentLaunches, maxConcurrentLaunches);
    }

    public async Task<IDisposable> AcquireAsync(CancellationToken ct = default)
    {
        await _semaphore.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            TimeSpan wait = TimeSpan.Zero;
            lock (_timeLock)
            {
                if (_lastLaunchUtc != DateTimeOffset.MinValue && _staggerDelay > TimeSpan.Zero)
                {
                    var elapsed = DateTimeOffset.UtcNow - _lastLaunchUtc;
                    if (elapsed < _staggerDelay)
                    {
                        wait = _staggerDelay - elapsed;
                    }
                }
            }

            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, ct).ConfigureAwait(false);
            }

            lock (_timeLock)
            {
                _lastLaunchUtc = DateTimeOffset.UtcNow;
            }

            return new Lease(_semaphore);
        }
        catch
        {
            _semaphore.Release();
            throw;
        }
    }

    public void Dispose() => _semaphore.Dispose();

    private sealed class Lease : IDisposable
    {
        private SemaphoreSlim? _sem;
        public Lease(SemaphoreSlim sem) => _sem = sem;
        public void Dispose() => Interlocked.Exchange(ref _sem, null)?.Release();
    }
}
