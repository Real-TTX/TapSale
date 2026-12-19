using System.Collections.Concurrent;

namespace TapSale.Services;

/// <summary>
/// Wakes the long polls (<c>GET wait</c>) of the people a change concerns. In memory: TapSale and MatCloud run as one instance. Who waits asks for
/// <see cref="Next"/> first and reads the state after it, so a change in between is not missed.
/// </summary>
public sealed class LiveSignals
{
    private readonly ConcurrentDictionary<long, TaskCompletionSource> _waiting = new();

    /// <summary>The next change that concerns a person.</summary>
    public Task Next(long personId) => _waiting.GetOrAdd(personId, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).Task;

    /// <summary>Tells these people that something of theirs changed (after the commit).</summary>
    public void Changed(IEnumerable<long> people)
    {
        foreach (var person in people)
        {
            if (_waiting.TryRemove(person, out var waiting))
            {
                waiting.TrySetResult();
            }
        }
    }
}
