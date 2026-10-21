using BistQuant.Domain.Entities;
using BistQuant.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BistQuant.Infrastructure.Services.Coordination;

/// <summary>Renewable cross-process leases. Callers must use the lease cancellation token for all work.</summary>
public sealed class DatabaseLeaseProvider(IServiceScopeFactory scopes, ILogger<DatabaseLeaseProvider> logger)
{
    public async Task<Lease?> TryAcquireAsync(string name, CancellationToken cancellationToken,
        TimeSpan? duration = null)
    {
        var ttl = duration ?? TimeSpan.FromMinutes(2);
        if (ttl < TimeSpan.FromMilliseconds(300)) throw new ArgumentOutOfRangeException(nameof(duration));
        var owner = Guid.NewGuid().ToString("N");
        var now = DateTime.UtcNow.Ticks;
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<BistQuantDbContext>();
        var changed = await db.ExecutionLeases.Where(x => x.Name == name && x.ExpiresAtTicks <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.Owner, owner)
                .SetProperty(x => x.ExpiresAtTicks, now + ttl.Ticks), cancellationToken);
        if (changed == 0)
        {
            if (await db.ExecutionLeases.AnyAsync(x => x.Name == name, cancellationToken)) return null;
            db.ExecutionLeases.Add(new ExecutionLease { Name = name, Owner = owner, ExpiresAtTicks = now + ttl.Ticks });
            try { await db.SaveChangesAsync(cancellationToken); }
            catch (DbUpdateException)
            {
                // A competing insert is expected. Do not hide a genuine database failure.
                if (await db.ExecutionLeases.AsNoTracking().AnyAsync(x => x.Name == name, cancellationToken)) return null;
                throw;
            }
        }
        return new Lease(scopes, logger, name, owner, ttl, cancellationToken);
    }

    public sealed class Lease : IAsyncDisposable
    {
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger _logger;
        private readonly string _name;
        private readonly string _owner;
        private readonly TimeSpan _ttl;
        private readonly CancellationTokenSource _work;
        private readonly CancellationTokenSource _renewal = new();
        private readonly Task _renewTask;
        public CancellationToken Token => _work.Token;

        internal Lease(IServiceScopeFactory scopes, ILogger logger, string name, string owner,
            TimeSpan ttl, CancellationToken cancellationToken)
        {
            _scopes = scopes; _logger = logger; _name = name; _owner = owner; _ttl = ttl;
            _work = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _work.CancelAfter(ttl);
            _renewTask = RenewAsync();
        }

        private async Task RenewAsync()
        {
            try
            {
                using var timer = new PeriodicTimer(_ttl / 3);
                while (await timer.WaitForNextTickAsync(_renewal.Token))
                {
                    using var scope = _scopes.CreateScope();
                    var db = scope.ServiceProvider.GetRequiredService<BistQuantDbContext>();
                    var now = DateTime.UtcNow.Ticks;
                    // A lease that already expired cannot be resurrected by its old owner.
                    var changed = await db.ExecutionLeases
                        .Where(x => x.Name == _name && x.Owner == _owner && x.ExpiresAtTicks > now)
                        .ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAtTicks, now + _ttl.Ticks), _renewal.Token);
                    if (changed == 0) { await _work.CancelAsync(); return; }
                    if (_work.IsCancellationRequested) return;
                    _work.CancelAfter(_ttl);
                }
            }
            catch (OperationCanceledException) when (_renewal.IsCancellationRequested) { }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Lease {Name} renewal failed; cancelling work", _name);
                await _work.CancelAsync();
            }
        }

        public async ValueTask DisposeAsync()
        {
            await _renewal.CancelAsync();
            await _renewTask;
            await _work.CancelAsync();
            try
            {
                using var scope = _scopes.CreateScope();
                var db = scope.ServiceProvider.GetRequiredService<BistQuantDbContext>();
                await db.ExecutionLeases.Where(x => x.Name == _name && x.Owner == _owner)
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.ExpiresAtTicks, 0L));
            }
            catch (Exception ex) { _logger.LogWarning(ex, "Lease {Name} will expire without explicit release", _name); }
            _renewal.Dispose(); _work.Dispose();
        }
    }
}
