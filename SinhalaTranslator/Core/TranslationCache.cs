namespace SinhalaTranslator.Core;

/// <summary>
/// Remembers the last few translations so selecting the same paragraph again is instant
/// and doesn't use any of the free quota.
/// </summary>
public sealed class TranslationCache
{
    private readonly int _capacity;
    private readonly LinkedList<(string Key, string Value)> _order = new();
    private readonly Dictionary<string, LinkedListNode<(string Key, string Value)>> _map = new();

    public TranslationCache(int capacity = 20) => _capacity = Math.Max(1, capacity);

    public static string MakeKey(string model, string english) =>
        model + "\u0001" + string.Join(' ', english.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public bool TryGet(string key, out string value)
    {
        if (_map.TryGetValue(key, out var node))
        {
            _order.Remove(node);
            _order.AddFirst(node);
            value = node.Value.Value;
            return true;
        }
        value = string.Empty;
        return false;
    }

    public void Add(string key, string value)
    {
        if (_map.TryGetValue(key, out var existing))
        {
            _order.Remove(existing);
            _map.Remove(key);
        }
        var node = _order.AddFirst((key, value));
        _map[key] = node;
        while (_order.Count > _capacity)
        {
            var last = _order.Last!;
            _order.RemoveLast();
            _map.Remove(last.Value.Key);
        }
    }
}
