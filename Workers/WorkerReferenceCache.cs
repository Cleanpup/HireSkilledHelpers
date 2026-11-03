using System;
using System.Collections.Generic;

namespace HireSkilledHelpers.Workers;

/// <summary>Live references first; one batched world discovery at most per cooldown on misses.</summary>
internal sealed class WorkerReferenceCache<T> where T : class
{
    private readonly Dictionary<string, T> references = new(StringComparer.OrdinalIgnoreCase);
    private int? lastDiscoveryTick;
    public T this[string id] { set => this.references[id] = value; }
    public bool TryGetValue(string id, out T? value) => this.references.TryGetValue(id, out value);
    public void Clear() { this.references.Clear(); this.lastDiscoveryTick = null; }
    public void Remove(string id) { this.references.Remove(id); this.lastDiscoveryTick = null; }

    public T? Find(string id, int tick, Func<T, bool> isLive,
        Func<IEnumerable<KeyValuePair<string, T>>> discover, bool forceDiscovery = false)
    {
        if (this.references.TryGetValue(id, out T? cached) && isLive(cached)) return cached;
        if (!forceDiscovery && this.lastDiscoveryTick is int last && tick >= last && tick - last < 60) return null;
        this.lastDiscoveryTick = tick;
        foreach (KeyValuePair<string, T> pair in discover()) this.references[pair.Key] = pair.Value;
        return this.references.TryGetValue(id, out T? found) && isLive(found) ? found : null;
    }
}
