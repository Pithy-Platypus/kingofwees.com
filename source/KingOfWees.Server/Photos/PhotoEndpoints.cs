using KingOfWees.Server.King;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace KingOfWees.Server.Photos;

public static class PhotoEndpoints
{
    // Reads: no device key needed, open to every country.
    public static void MapPhotoReads(this RouteGroupBuilder king)
    {
        king.MapGet("/photos", ListPhotos);
        king.MapGet("/photos/{id}", GetPhoto);
        king.MapGet("/photos/{id}/full", (string id, HiddenSets hidden, IPhotoStore photos, PhotoVisibility visibility, IPhotoBlobStore files, PhotoFileTags tags, HttpContext context, CancellationToken ct) =>
            ServeAsync(id, PhotoFiles.Full(id), null, hidden, photos, visibility, files, tags, context, ct)).RequireRateLimiting(KingPolicies.PhotoFiles);
        king.MapGet("/photos/{id}/thumb", (string id, HiddenSets hidden, IPhotoStore photos, PhotoVisibility visibility, IPhotoBlobStore files, PhotoFileTags tags, HttpContext context, CancellationToken ct) =>
            ServeAsync(id, PhotoFiles.Thumbnail(id), null, hidden, photos, visibility, files, tags, context, ct)).RequireRateLimiting(KingPolicies.PhotoFiles);
        // For the 48-pixel pictures beside entries (about 10 kB against a thumbnail's 55). A photo posted before this size
        // existed, or from a page loaded before it did, has none: its thumbnail answers.
        king.MapGet("/photos/{id}/small", (string id, HiddenSets hidden, IPhotoStore photos, PhotoVisibility visibility, IPhotoBlobStore files, PhotoFileTags tags, HttpContext context, CancellationToken ct) =>
            ServeAsync(id, PhotoFiles.Small(id), PhotoFiles.Thumbnail(id), hidden, photos, visibility, files, tags, context, ct)).RequireRateLimiting(KingPolicies.PhotoFiles);
    }

    // Only while visible — asked of the store once a minute per photo (PhotoVisibility), not fifty times a page.
    // Private and an hour at most, so a photo an admin hides leaves everyone's view soon after (a shared cache, should a
    // proxy ever sit in front, keeps nothing). After the hour the browser asks again with the file's tag and gets a 304
    // without the bytes — from the tag remembered at the file's last serving (PhotoFileTags), so storage isn't asked,
    // or else from the file's own tag. The visibility check still comes first.
    private static async Task<Results<FileStreamHttpResult, NotFound, StatusCodeHttpResult>> ServeAsync(
        string id, string fileName, string? fallbackName, HiddenSets hidden, IPhotoStore photos, PhotoVisibility visibility,
        IPhotoBlobStore files, PhotoFileTags tags, HttpContext context, CancellationToken cancellationToken)
    {
        if (!visibility.IsRemembered(id))
        {
            if (await photos.FindVisibleAsync(hidden, id, cancellationToken) is null) return TypedResults.NotFound();
            visibility.Remember(id);
        }

        const string cacheControl = "private, max-age=3600";
        var served = tags.Find(fileName);
        if (served is not null)
        {
            var tag = new EntityTagHeaderValue(served.ETag);
            if (context.Request.GetTypedHeaders().IfNoneMatch.Any(asked => asked.Compare(tag, useStrongComparison: false)))
            {
                context.Response.Headers.CacheControl = cacheControl;
                context.Response.GetTypedHeaders().ETag = tag;
                return TypedResults.StatusCode(StatusCodes.Status304NotModified);
            }
        }

        var storedName = served?.StoredName ?? fileName;
        var file = await files.OpenAsync(storedName, cancellationToken);
        if (file is null && served is null && fallbackName is not null)
        {
            storedName = fallbackName;
            file = await files.OpenAsync(storedName, cancellationToken);
        }
        if (file is null) return TypedResults.NotFound();

        tags.Remember(fileName, storedName, file.ETag);
        context.Response.Headers.CacheControl = cacheControl;
        return TypedResults.Stream(file.Content, "image/jpeg", lastModified: file.LastModified, entityTag: new EntityTagHeaderValue(file.ETag));
    }
    // The page's photos are remembered visible for the fifty thumbnails that follow (PhotoVisibility).
    private static async Task<Ok<PhotosPage>> ListPhotos(
        [AsParameters] PhotosQuery query, HiddenSets hidden, IPhotoStore photos, PhotoVisibility visibility, IKingEventStore events,
        EventViewer viewer, CancellationToken cancellationToken)
    {
        var limit = query.Limit ?? Paging.DefaultLimit;
        // The validator has already checked that the cursor names a photo.
        var before = query.Before is null ? null : await photos.FindAsync(query.Before, cancellationToken);
        var (page, next) = Paging.Page(await photos.GetPageAsync(hidden, before, limit + 1, cancellationToken), limit, p => p.Id);
        visibility.Remember(page);
        return TypedResults.Ok(new PhotosPage(await PhotoViews(viewer, page, events, cancellationToken), next));
    }

    // One photo, as the list shows it: a link to /photos/{id} may name one older than the page's first 50.
    private static async Task<Results<Ok<PhotoView>, NotFound>> GetPhoto(
        string id, HiddenSets hidden, IKingEventStore events, IPhotoStore photos, PhotoVisibility visibility, EventViewer viewer,
        CancellationToken cancellationToken)
    {
        if (await photos.FindVisibleAsync(hidden, id, cancellationToken) is not { } photo) return TypedResults.NotFound();
        visibility.Remember(id);
        return TypedResults.Ok((await PhotoViews(viewer, [photo], events, cancellationToken))[0]);
    }

    // Each photo with its entry, shown as in history. A visible photo's entry is visible too: same device, and a hidden
    // entry hides its photo.
    internal static async Task<IReadOnlyList<PhotoView>> PhotoViews(
        EventViewer viewer, IReadOnlyList<Photo> page, IKingEventStore events, CancellationToken cancellationToken)
    {
        // One read for the page's entries, not one per photo: up to 100 photos on a public, anonymous page.
        var entries = (await events.FindManyAsync([.. page.Select(p => p.EventId).OfType<string>().Distinct()], cancellationToken))
            .ToDictionary(e => e.Id);
        var view = await viewer.ViewsAsync(entries.Values, cancellationToken);
        return [.. page.Select(p => new PhotoView(
            p.Id, p.PostedAt, p.ReporterName, p.EventId is { } id && entries.TryGetValue(id, out var entry) ? view(entry) : null))];
    }

    // Called only on the /api/king writes group (KingEndpoints), which carries CanPost, the write limit and the US check.
    // No antiforgery tokens: the site has no cookies to ride on. What stops another site making visitors' browsers post
    // here (through their US addresses) is the X-Reporter-Key header both uploads require. The size limits stop an
    // oversized body before it's read.
    public static void MapPhotoWrites(this RouteGroupBuilder writes)
    {
        writes.MapPost("/events/{id}/photo", AddPhoto).WithPhotoUploadLimits();
        writes.MapPost("/photos", SharePhoto).WithPhotoUploadLimits();
        writes.MapDelete("/photos/{id}", DeletePhoto);
    }

    private static RouteHandlerBuilder WithPhotoUploadLimits(this RouteHandlerBuilder endpoint) =>
        endpoint.DisableAntiforgery()
            .WithMetadata(PhotoUploadEndpoint.Instance)
            .WithMetadata(new RequestSizeLimitAttribute(PhotoRules.MaxRequestBytes))
            .WithFormOptions(multipartBodyLengthLimit: PhotoRules.MaxRequestBytes);

    // A photo on one's own entry, within the undo window: sightings and feedings where King was seen; one per entry.
    // Ten arguments at most: with a [FromForm] parameter, an eleventh makes the endpoint filter context fail to compile
    // at the first request (every route is compiled then, so every test fails) — ASP.NET Core 10.0.
    private static async Task<Results<Created<PhotoView>, NotFound, ProblemHttpResult>> AddPhoto(
        string id, [FromForm] AddPhotoForm form, [FromHeader(Name = KingEndpoints.ReporterKeyHeader)] string reporterKey,
        IKingEventStore events, IPhotoStore photos, IPhotoBlobStore files, TimeProvider clock, KingMetrics metrics, EventViewer viewer,
        CancellationToken cancellationToken)
    {
        var kingEvent = await events.FindAsync(id, cancellationToken);
        switch (KingEndpoints.CheckOwnRecent(kingEvent?.ReporterKey, kingEvent?.OccurredAt, reporterKey, clock))
        {
            case KingEndpoints.OwnRecent.NotFound: return TypedResults.NotFound();
            case KingEndpoints.OwnRecent.Expired: return KingEndpoints.UndoExpired();
        }
        if (!kingEvent!.SawKing)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status400BadRequest, type: "photo.leftOut");
        }
        if (await photos.FindByEventAsync(id, cancellationToken) is not null)
        {
            return TypedResults.Problem(statusCode: StatusCodes.Status409Conflict, type: "photo.exists");
        }

        var now = clock.GetUtcNow();
        var photo = new Photo(Guid.CreateVersion7(now).ToString(), id, now, reporterKey, kingEvent.ReporterName);
        await StoreAsync(photo, form.Photo!, form.Thumbnail!, form.Small, photos, files, cancellationToken);
        metrics.PhotoPosted(kingEvent.Kind == KingEventKind.Seen ? "sighting" : "feeding");
        var view = await viewer.ViewsAsync([kingEvent], cancellationToken);
        return TypedResults.Created((string?)null, new PhotoView(photo.Id, photo.PostedAt, photo.ReporterName, view(kingEvent)));
    }

    // A photo on its own: never an entry, so never a sighting.
    private static async Task<Created<PhotoView>> SharePhoto(
        [AsParameters] SharePhotoForm form, IPhotoStore photos, IPhotoBlobStore files, TimeProvider clock, KingMetrics metrics,
        CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var photo = new Photo(Guid.CreateVersion7(now).ToString(), null, now, form.ReporterKey!, form.CleanReporterName);
        await StoreAsync(photo, form.Photo!, form.Thumbnail!, form.Small, photos, files, cancellationToken);
        metrics.PhotoPosted("shared");
        return TypedResults.Created((string?)null, new PhotoView(photo.Id, photo.PostedAt, photo.ReporterName, Event: null));
    }

    private static async Task<Results<NoContent, NotFound, ProblemHttpResult>> DeletePhoto(
        string id, [FromHeader(Name = KingEndpoints.ReporterKeyHeader)] string reporterKey,
        IPhotoStore photos, IPhotoBlobStore files, TimeProvider clock, CancellationToken cancellationToken)
    {
        var photo = await photos.FindAsync(id, cancellationToken);
        switch (KingEndpoints.CheckOwnRecent(photo?.ReporterKey, photo?.PostedAt, reporterKey, clock))
        {
            case KingEndpoints.OwnRecent.NotFound: return TypedResults.NotFound();
            case KingEndpoints.OwnRecent.Expired: return KingEndpoints.UndoExpired();
        }

        await DeleteWithFilesAsync(photo!, photos, files, cancellationToken);
        return TypedResults.NoContent();
    }

    // Files first, record last: a record never points at files that aren't there. Only what Strip returns is stored
    // (the validator has already checked that each file is a whole JPEG). The small size is there only when the page sent one.
    private static async Task StoreAsync(
        Photo photo, IFormFile full, IFormFile thumbnail, IFormFile? small, IPhotoStore photos, IPhotoBlobStore files,
        CancellationToken cancellationToken)
    {
        foreach (var (name, file) in new[] { (PhotoFiles.Full(photo.Id), full), (PhotoFiles.Thumbnail(photo.Id), thumbnail), (PhotoFiles.Small(photo.Id), small) })
        {
            if (file is null) continue;
            var stripped = JpegMetadata.Strip(await PhotoRules.ReadAllAsync(file, cancellationToken))!;
            await files.PutAsync(name, new MemoryStream(stripped), cancellationToken);
        }
        await photos.AddAsync(photo, cancellationToken);
    }

    // Record first, files last: a record never points at files that are gone.
    internal static async Task DeleteWithFilesAsync(Photo photo, IPhotoStore photos, IPhotoBlobStore files, CancellationToken cancellationToken)
    {
        await photos.DeleteAsync(photo.Id, cancellationToken);
        await files.DeleteAsync(PhotoFiles.Full(photo.Id), cancellationToken);
        await files.DeleteAsync(PhotoFiles.Thumbnail(photo.Id), cancellationToken);
        await files.DeleteAsync(PhotoFiles.Small(photo.Id), cancellationToken);
    }
}
