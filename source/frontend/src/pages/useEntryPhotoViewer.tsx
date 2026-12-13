import { useEffect, useMemo, useRef, useState, type RefObject } from 'react';
import { FormattedMessage } from 'react-intl';
import type { KingEventView, PhotoView, SpotView } from '../king/api';
import { PhotoViewer } from './PhotoViewer';
import { viewerMessages } from './viewerMessages';

// The photos page's viewer over a list of entries (Home's Lately, the history log), moving through that list's own
// photos (Wallie, 2026-12-13). The address stays the page's: opening pushes one step that only carries a mark, so the
// browser's Back closes the viewer, and the viewer opens from a tap only — never from a mark a reload, Forward or
// another page left behind.

const MARK = 'photoViewer';

const marked = () => {
  const state: unknown = window.history.state;
  return typeof state === 'object' && state !== null && MARK in state;
};

/** `last` is the photo last shown, for focus on close; `gone` says its file couldn't be loaded. */
type Shown = { id: string | null; last: string | null; gone: boolean };

type Options = {
  /** The entries on the page, newest first; those with a photo are the viewer's photos. */
  events: KingEventView[];
  spots: SpotView[];
  /** Takes focus on close when the photo's thumbnail is no longer on the page. */
  heading: RefObject<HTMLElement | null>;
  /** The page has older entries it hasn't loaded: `load` loads them and answers them (none when it failed). */
  older?: { loading: boolean; load: () => Promise<KingEventView[]> } | null;
};

export function useEntryPhotoViewer({ events, spots, heading, older = null }: Options) {
  const [shown, setShown] = useState<Shown>({ id: null, last: null, gone: false });
  const links = useRef(new Map<string, HTMLAnchorElement>());
  const notice = useRef<HTMLParagraphElement>(null);
  const closing = useRef(false);
  // Kept between renders (the app re-renders every 30 seconds): a new list would fetch the viewer's neighbours again.
  const photos = useMemo(
    () =>
      events.flatMap((e): PhotoView[] =>
        e.photoId === null ? [] : [{ id: e.photoId, postedAt: e.occurredAt, reporterName: e.reporterName, event: e }],
      ),
    [events],
  );
  // The id, not a place in the list: the list can change under an open viewer (an undo or a hide already on its way).
  const index = photos.findIndex((p) => p.id === shown.id);

  useEffect(() => {
    const clearMark = () => {
      if (marked()) window.history.replaceState(null, '');
    };
    // Back from the viewer's step closes it; any other step finds it closed already.
    const onPopState = () => {
      clearMark();
      setShown((s) => (s.id === null ? s : { ...s, id: null }));
    };
    clearMark();
    window.addEventListener('popstate', onPopState);
    return () => window.removeEventListener('popstate', onPopState);
  }, []);

  useEffect(() => {
    if (shown.id !== null || shown.last === null) return;
    if (shown.gone) notice.current?.focus();
    else (links.current.get(shown.last) ?? heading.current)?.focus();
  }, [shown, heading]);

  const open = (id: string) => {
    closing.current = false;
    window.history.pushState({ [MARK]: true }, '');
    setShown({ id, last: id, gone: false });
  };
  const show = (id: string) => setShown((s) => (s.id === null ? s : { ...s, id, last: id }));
  const close = () => {
    // In a browser Escape reaches both the viewer's keydown and the dialog's cancel: the second call is nothing.
    if (closing.current) return;
    closing.current = true;
    if (marked()) window.history.back();
    else setShown((s) => ({ ...s, id: null }));
  };
  // The open photo left the list: its step is taken back, which closes the viewer like the browser's Back.
  useEffect(() => {
    if (shown.id === null || index >= 0 || closing.current || !marked()) return;
    closing.current = true;
    window.history.back();
  }, [shown.id, index]);

  return {
    open,
    /** For a thumbnail's link, so focus can return to it. */
    linkRef: (id: string) => (element: HTMLAnchorElement | null) => {
      if (element) links.current.set(id, element);
      else links.current.delete(id);
    },
    viewer:
      index < 0 ? null : (
        <PhotoViewer
          photos={photos}
          index={index}
          spots={spots}
          hasOlder={older !== null}
          loadingOlder={older?.loading ?? false}
          onIndex={(i) => {
            const photo = photos[i];
            if (photo) show(photo.id);
          }}
          onLoadOlder={() => {
            // Past the last loaded photo: the older entries' first photo is the next, if they have one.
            void older?.load().then((loaded) => {
              const first = loaded.find((e) => e.photoId !== null)?.photoId;
              if (first) show(first);
            });
          }}
          onClose={close}
          onGone={() => {
            setShown((s) => ({ ...s, gone: true }));
            close();
          }}
        />
      ),
    notice: shown.gone && (
      <p ref={notice} tabIndex={-1} role="status" className="screen-hint">
        <FormattedMessage {...viewerMessages.gone} />
      </p>
    ),
  };
}
