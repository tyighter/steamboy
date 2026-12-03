namespace FakeSteam.Presentation;
// Values are built outside the lock; recency, limits and eviction are synchronized.
internal sealed class BoundedCache<TKey,TValue>(int capacity,long budget=long.MaxValue) where TKey:notnull
{
    private sealed record Entry(TValue Value,LinkedListNode<TKey> Node,long Cost);
    private readonly object gate=new();private readonly Dictionary<TKey,Entry> entries=[];private readonly LinkedList<TKey> order=[];private long bytes;
    internal int Count {get{lock(gate)return entries.Count;}}
    internal long Bytes {get{lock(gate)return bytes;}}
    internal TValue GetOrAdd(TKey key,Func<TKey,TValue> create){lock(gate){if(entries.TryGetValue(key,out var hit)){order.Remove(hit.Node);order.AddLast(hit.Node);return hit.Value;}}
        var value=create(key);lock(gate){if(entries.TryGetValue(key,out var hit)){order.Remove(hit.Node);order.AddLast(hit.Node);return hit.Value;}entries[key]=new(value,order.AddLast(key),0);Trim();return value;}}
    internal void SetCost(TKey key,TValue value,long cost){lock(gate){if(!entries.TryGetValue(key,out var item)||!EqualityComparer<TValue>.Default.Equals(item.Value,value))return;bytes-=item.Cost;entries[key]=item with{Cost=Math.Max(0,cost)};bytes+=Math.Max(0,cost);Trim();}}
    internal void Remove(TKey key,TValue value){lock(gate){if(entries.TryGetValue(key,out var item)&&EqualityComparer<TValue>.Default.Equals(item.Value,value)){entries.Remove(key);order.Remove(item.Node);bytes-=item.Cost;}}}
    private void Trim(){while((entries.Count>capacity||bytes>budget)&&order.First is {} node){var entry=entries[node.Value];bytes-=entry.Cost;entries.Remove(node.Value);order.RemoveFirst();}}
}
