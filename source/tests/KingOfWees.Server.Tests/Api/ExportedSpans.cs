using System.Collections;
using System.Diagnostics;

namespace KingOfWees.Server.Tests.Api;

/// <summary>
/// Where a test's in-memory exporter puts its spans. The exporter adds from the request's thread, just after the
/// response completes, and takes no lock: a plain <see cref="List{T}"/> read by the test at that moment throws
/// "Collection was modified", and a <c>lock</c> around the read alone excludes nothing. Here every add and every read
/// share one lock, and a read walks a copy.
/// </summary>
internal sealed class ExportedSpans : ICollection<Activity>
{
    private readonly List<Activity> _spans = [];

    public int Count { get { lock (_spans) return _spans.Count; } }
    public bool IsReadOnly => false;

    public void Add(Activity item) { lock (_spans) _spans.Add(item); }
    public void Clear() { lock (_spans) _spans.Clear(); }
    public bool Contains(Activity item) { lock (_spans) return _spans.Contains(item); }
    public void CopyTo(Activity[] array, int arrayIndex) { lock (_spans) _spans.CopyTo(array, arrayIndex); }
    public bool Remove(Activity item) { lock (_spans) return _spans.Remove(item); }

    public IEnumerator<Activity> GetEnumerator()
    {
        Activity[] copy;
        lock (_spans) copy = [.. _spans];
        return ((IEnumerable<Activity>)copy).GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
