using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace TapSale.Fiscal;

/// <summary>The key of the provider and the PIN of a device, encrypted with the keys of the host (its data volume): in a copy of the database alone they are worth nothing.</summary>
public sealed class FiscalSecrets(IDataProtectionProvider protection)
{
    private readonly IDataProtector _protector = protection.CreateProtector("TapSale.Fiscal.v1");

    public string Protect(string text) => _protector.Protect(text);

    /// <summary>The text; null when there is none or the keys of the host are others (a database put into another installation).</summary>
    public string? Read(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        try
        {
            return _protector.Unprotect(text);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public TseAccess? Access(BusinessRow? business) => Read(business?.ApiKey) is { } key && Read(business?.ApiSecret) is { } secret ? new TseAccess(key, secret) : null;

    /// <summary>A PIN nobody knows but this server.</summary>
    public static string NewPin() => RandomNumberGenerator.GetString("0123456789", 12);
}

/// <summary>
/// A device does one thing at a time: the calls of this server to one wait for each other (a singleton). And it remembers a device that was just not there: while one is away,
/// the customers do not wait for it one by one – the beginning of every order asks it again.
/// </summary>
public sealed class TseGate(TimeProvider clock)
{
    private static readonly TimeSpan Away = TimeSpan.FromSeconds(20);

    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _gates = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _failed = new();

    public bool IsAway(Guid device) => _failed.TryGetValue(device, out var at) && clock.GetUtcNow() - at < Away;

    public void Failed(Guid device) => _failed[device] = clock.GetUtcNow();

    public void Answered(Guid device) => _failed.TryRemove(device, out _);

    /// <summary>The turn at a device; null when it did not come in time.</summary>
    public async Task<IDisposable?> EnterAsync(Guid device, TimeSpan patience, CancellationToken ct)
    {
        var gate = _gates.GetOrAdd(device, _ => new SemaphoreSlim(1, 1));
        return await gate.WaitAsync(patience, ct) ? new Turn(gate) : null;
    }

    private sealed class Turn(SemaphoreSlim gate) : IDisposable
    {
        private SemaphoreSlim? _gate = gate;

        public void Dispose() => Interlocked.Exchange(ref _gate, null)?.Release();
    }
}
