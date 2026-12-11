import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, isPostingRefused, kingApi, photoUrl } from './api';

const fetchMock = vi.fn();

beforeEach(() => vi.stubGlobal('fetch', fetchMock));
afterEach(() => {
  vi.unstubAllGlobals();
  fetchMock.mockReset();
});

const respond = (status: number, body?: unknown) =>
  fetchMock.mockResolvedValueOnce(new Response(body === undefined ? null : JSON.stringify(body), { status }));

describe('kingApi', () => {
  it('gets the status', async () => {
    const status = { lastFed: null, lastSeen: null, recent: [] };
    respond(200, status);

    await expect(kingApi.getStatus()).resolves.toEqual(status);
    expect(fetchMock).toHaveBeenCalledWith('/api/king/status', undefined);
  });

  it('gets the server’s and the served frontend’s versions', async () => {
    const versions = { server: { version: '2026.10.18+f349dc1e5d2a' }, frontend: { version: null } };
    respond(200, versions);

    await expect(kingApi.getVersion()).resolves.toEqual(versions);
    expect(fetchMock).toHaveBeenCalledWith('/api/version', undefined);
  });

  it.each([
    ['seen', 30, '/api/king/heat?layer=seen&days=30'],
    ['fed', 7, '/api/king/heat?layer=fed&days=7'],
    ['seen', 'all', '/api/king/heat?layer=seen'],
  ] as const)('gets the %s heat cells for %s days', async (layer, range, url) => {
    const cells = [{ location: { latitude: 45.523, longitude: -122.677 }, count: 2, spotName: null }];
    respond(200, { cells });

    await expect(kingApi.getHeat(layer, range)).resolves.toEqual(cells);
    expect(fetchMock).toHaveBeenCalledWith(url, undefined);
  });

  it('gets the habits in one answer, every range’s court included', async () => {
    const habits = { entries: [], courts: { 7: [], 30: [], all: [{ name: 'Sunny', feedings: 2 }] } };
    respond(200, habits);

    await expect(kingApi.getHabits()).resolves.toEqual(habits);
    expect(fetchMock).toHaveBeenCalledWith('/api/king/habits', undefined);
  });

  it.each([
    [undefined, '/api/king/history'],
    ['id/with?odd&chars', '/api/king/history?before=id%2Fwith%3Fodd%26chars'],
  ])('gets a page of history before %s', async (before, url) => {
    const page = { events: [], next: 'e9' };
    respond(200, page);

    await expect(kingApi.getHistory(before)).resolves.toEqual(page);
    expect(fetchMock).toHaveBeenCalledWith(url, undefined);
  });

  it('posts a feeding as JSON and returns the created event', async () => {
    const created = { id: 'e1', kind: 'fed', occurredAt: '2026-10-08T12:00:00Z', reporterName: 'Sunny', foods: ['dry', 'treats'], sawKing: false };
    respond(201, created);

    await expect(
      kingApi.logFeeding({ reporterKey: 'k', reporterName: 'Sunny', foods: ['dry', 'treats'], sawKing: false }),
    ).resolves.toEqual(created);
    const [url, init] = fetchMock.mock.calls[0]!;
    expect(url).toBe('/api/king/feedings');
    expect(init.method).toBe('POST');
    expect(init.headers).toEqual({ 'Content-Type': 'application/json' });
    expect(JSON.parse(init.body)).toEqual({ reporterKey: 'k', reporterName: 'Sunny', foods: ['dry', 'treats'], sawKing: false });
  });

  it('posts a sighting', async () => {
    respond(201, { id: 'e2', kind: 'seen' });

    await kingApi.logSighting({ reporterKey: 'k' });

    expect(fetchMock.mock.calls[0]![0]).toBe('/api/king/sightings');
    expect(JSON.parse(fetchMock.mock.calls[0]![1].body)).toEqual({ reporterKey: 'k' });
  });

  it('posts a sighting with its location rounded to about a block, whatever precision it was given', async () => {
    respond(201, { id: 'e3', kind: 'seen' });

    await kingApi.logSighting({ reporterKey: 'k', location: { latitude: 45.523456, longitude: -122.676543 } });

    expect(JSON.parse(fetchMock.mock.calls[0]![1].body)).toEqual({
      reporterKey: 'k',
      location: { latitude: 45.523, longitude: -122.677 },
    });
  });

  it('adds a spot with its location rounded', async () => {
    const created = { id: 's1', name: 'Corner', location: { latitude: 45.523, longitude: -122.677 } };
    respond(201, created);

    await expect(
      kingApi.addSpot({ reporterKey: 'k', name: 'Corner', location: { latitude: 45.523456, longitude: -122.676543 } }),
    ).resolves.toEqual(created);
    const [url, init] = fetchMock.mock.calls[0]!;
    expect(url).toBe('/api/king/spots');
    expect(JSON.parse(init.body)).toEqual({ reporterKey: 'k', name: 'Corner', location: { latitude: 45.523, longitude: -122.677 } });
  });

  it('lists the spots', async () => {
    respond(200, []);

    await expect(kingApi.listSpots()).resolves.toEqual([]);
    expect(fetchMock).toHaveBeenCalledWith('/api/king/spots', undefined);
  });

  it('gets the map center, or null when the site has no map', async () => {
    respond(200, { center: { latitude: 45.523, longitude: -122.677 } });
    respond(404);

    await expect(kingApi.getMap()).resolves.toEqual({ latitude: 45.523, longitude: -122.677 });
    await expect(kingApi.getMap()).resolves.toBeNull();
    expect(fetchMock).toHaveBeenCalledWith('/api/king/map', undefined);
  });

  it('asks whether this visitor may post', async () => {
    respond(200, { allowed: false });

    await expect(kingApi.getPosting()).resolves.toBe(false);
    expect(fetchMock).toHaveBeenCalledWith('/api/king/posting', undefined);
  });

  it('tells a refusal to post (403) from other failures', () => {
    expect(isPostingRefused(new ApiError(403))).toBe(true);
    expect(isPostingRefused(new ApiError(401))).toBe(false);
    expect(isPostingRefused(new Error('offline'))).toBe(false);
  });

  it('undoes with the reporter key header and an encoded id', async () => {
    respond(204);

    await kingApi.undo('a/b', 'k');

    expect(fetchMock).toHaveBeenCalledWith('/api/king/events/a%2Fb', {
      method: 'DELETE',
      headers: { 'X-Reporter-Key': 'k' },
    });
  });

  it('adds a photo to an entry as a form with the three JPEGs, the reporter key header and an encoded id', async () => {
    const added = { id: 'p1', postedAt: '2026-10-08T12:00:00Z', reporterName: null, event: null };
    respond(201, added);
    const photo = new Blob(['full'], { type: 'image/jpeg' });
    const thumbnail = new Blob(['thumb'], { type: 'image/jpeg' });
    const small = new Blob(['small'], { type: 'image/jpeg' });

    await expect(kingApi.addPhoto('a/b', 'k', { photo, thumbnail, small })).resolves.toEqual(added);

    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toBe('/api/king/events/a%2Fb/photo');
    expect(init.method).toBe('POST');
    expect(init.headers).toEqual({ 'X-Reporter-Key': 'k' }); // the browser sets the multipart Content-Type and boundary
    const form = init.body as FormData;
    expect(await (form.get('photo') as File).text()).toBe('full');
    expect(await (form.get('thumbnail') as File).text()).toBe('thumb');
    expect(await (form.get('small') as File).text()).toBe('small');
    expect((form.get('photo') as File).name).toMatch(/\.jpg$/);
  });

  it('shares a photo as a form with the name when there is one and both JPEGs, the reporter key in a header', async () => {
    respond(201, { id: 'p1', postedAt: '2026-10-08T12:00:00Z', reporterName: 'Kael', event: null });
    respond(201, { id: 'p2', postedAt: '2026-10-08T12:00:00Z', reporterName: null, event: null });
    const files = { photo: new Blob(['full']), thumbnail: new Blob(['thumb']), small: new Blob(['small']) };

    await kingApi.sharePhoto({ reporterKey: 'k', reporterName: 'Kael' }, files);
    await kingApi.sharePhoto({ reporterKey: 'k' }, files);

    const [url, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    expect(url).toBe('/api/king/photos');
    expect(init.method).toBe('POST');
    // A header, never a form field: a custom header makes another site's page ask first, and the server says no.
    expect(init.headers).toEqual({ 'X-Reporter-Key': 'k' });
    const named = init.body as FormData;
    expect(named.has('reporterKey')).toBe(false);
    expect(named.get('reporterName')).toBe('Kael');
    expect(await (named.get('photo') as File).text()).toBe('full');
    expect(await (named.get('thumbnail') as File).text()).toBe('thumb');
    expect(await (named.get('small') as File).text()).toBe('small');
    expect((fetchMock.mock.calls[1]![1] as RequestInit).body).toSatisfy((form: FormData) => !form.has('reporterName'));
  });

  it.each([
    [undefined, '/api/king/photos'],
    ['a/b', '/api/king/photos?before=a%2Fb'],
  ])('gets a page of photos (before %s)', async (before, url) => {
    const page = { photos: [], next: null };
    respond(200, page);

    await expect(kingApi.getPhotos(before)).resolves.toEqual(page);
    expect(fetchMock).toHaveBeenCalledWith(url, undefined);
  });

  it('fetches one photo by its encoded id', async () => {
    const one = { id: 'a/b', postedAt: '2026-10-08T12:00:00.000Z', reporterName: null, event: null };
    respond(200, one);

    await expect(kingApi.getPhoto('a/b')).resolves.toEqual(one);
    expect(fetchMock).toHaveBeenCalledWith('/api/king/photos/a%2Fb', undefined);
  });

  it('builds the address of a photo’s files with an encoded id', () => {
    expect(photoUrl('a/b', 'thumb')).toBe('/api/king/photos/a%2Fb/thumb');
    expect(photoUrl('p1', 'full')).toBe('/api/king/photos/p1/full');
    expect(photoUrl('p1', 'small')).toBe('/api/king/photos/p1/small');
  });

  it('renames an entry with the reporter key header and an encoded id; no name is sent as null', async () => {
    respond(204);
    respond(204);

    await kingApi.renameEvent('a/b', 'k', 'Kael');
    await kingApi.renameEvent('a/b', 'k', null);

    const headers = { 'X-Reporter-Key': 'k', 'Content-Type': 'application/json' };
    expect(fetchMock).toHaveBeenNthCalledWith(1, '/api/king/events/a%2Fb', {
      method: 'PATCH',
      headers,
      body: JSON.stringify({ reporterName: 'Kael' }),
    });
    expect(fetchMock).toHaveBeenNthCalledWith(2, '/api/king/events/a%2Fb', {
      method: 'PATCH',
      headers,
      body: JSON.stringify({ reporterName: null }),
    });
  });

  it('a 400 carries the server’s validation codes; other failures carry none', async () => {
    respond(400, { errors: { name: ['name.taken'], spotId: ['spotId.unknown'] } });
    respond(500, { title: 'boom' });

    const invalid = await kingApi.getStatus().catch((e: unknown) => e);
    const failed = await kingApi.getStatus().catch((e: unknown) => e);

    expect((invalid as ApiError).codes).toEqual(['name.taken', 'spotId.unknown']);
    expect((failed as ApiError).codes).toEqual([]);
  });

  it('a 400 that isn’t a validation answer carries no codes', async () => {
    fetchMock.mockResolvedValueOnce(new Response('not json', { status: 400 }));

    const error = await kingApi.getStatus().catch((e: unknown) => e);

    expect((error as ApiError).status).toBe(400);
    expect((error as ApiError).codes).toEqual([]);
  });

  it('deletes one’s own photo with the reporter key header and an encoded id', async () => {
    respond(204);

    await kingApi.deletePhoto('a/b', 'k');

    expect(fetchMock).toHaveBeenCalledWith('/api/king/photos/a%2Fb', {
      method: 'DELETE',
      headers: { 'X-Reporter-Key': 'k' },
    });
  });

  it.each([
    ['getStatus', () => kingApi.getStatus()],
    ['logFeeding', () => kingApi.logFeeding({ reporterKey: 'k', foods: [], sawKing: true })],
    ['undo', () => kingApi.undo('e1', 'k')],
    ['deletePhoto', () => kingApi.deletePhoto('p1', 'k')],
    ['getMap', () => kingApi.getMap()],
  ])('%s throws ApiError carrying the status on failure', async (_name, call) => {
    respond(409, { type: 'undo.expired' });

    const error = await call().catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).status).toBe(409);
  });
});
