using System.Collections.Concurrent;

namespace KingOfWees.Server.Photos;

/// <summary>
/// Remembers, for each photo file that has been served, which stored file answered and its tag. Files are written once
/// and never changed, so a browser asking again with that tag gets its 304 without a round trip to storage (40–100 ms
/// each), and a photo from before the small size existed is asked for its small file once, not at every view. Nothing
/// here decides whether a photo may be seen: the visibility check comes first, every time. Why → docs/patterns/photos.md.
/// </summary>
public sealed class PhotoFileTags
{
    // One entry per file ever served since the app started: bounded by the photos there are.
    private readonly ConcurrentDictionary<string, Served> _served = new();

    public Served? Find(string requestedName) => _served.GetValueOrDefault(requestedName);

    public void Remember(string requestedName, string storedName, string etag) => _served[requestedName] = new Served(storedName, etag);

    /// <param name="StoredName">The file that answered: the requested one, or the thumbnail standing in for a missing small size.</param>
    public sealed record Served(string StoredName, string ETag);
}
