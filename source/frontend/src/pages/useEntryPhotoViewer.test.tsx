import { useRef } from 'react';
import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { KingEventView } from '../king/api';
import { ActivityItem } from '../king/ActivityItem';
import { event } from '../test/fakeApi';
import { renderInEnglish } from '../test/render';
import { useEntryPhotoViewer } from './useEntryPhotoViewer';

const day = (d: number) => new Date(`2026-10-0${d}T10:00:00`).toISOString();
const seen = (d: number, reporterName: string, photoId: string | null) =>
  event({ id: `e${d}`, kind: 'seen', occurredAt: day(d), reporterName, photoId });

const kael = seen(8, 'Kael', 'p3');
const noPhoto = seen(7, 'Nobody', null);
const sarah = seen(6, 'Sarah', 'p2');
const sunny = seen(5, 'Sunny', 'p1');
const entries = [kael, noPhoto, sarah, sunny];

type Older = { loading: boolean; load: () => Promise<KingEventView[]> };

// A page as Home and History use the hook: a heading, the notice, a list of entries, the viewer.
function Page({ events, older = null }: { events: KingEventView[]; older?: Older | null }) {
  const heading = useRef<HTMLHeadingElement>(null);
  const photos = useEntryPhotoViewer({ events, spots: [], heading, older });
  return (
    <>
      <h2 ref={heading} tabIndex={-1}>
        {'Entries'}
      </h2>
      {photos.notice}
      <ul>
        {events.map((e) => (
          <ActivityItem
            key={e.id}
            event={e}
            spots={[]}
            time="10:00 AM"
            onOpenPhoto={photos.open}
            photoRef={e.photoId ? photos.linkRef(e.photoId) : undefined}
          />
        ))}
      </ul>
      {photos.viewer}
    </>
  );
}

const thumbnail = (name: string) => screen.getByRole('link', { name: new RegExp(`^Photo from a sighting by ${name}`) });
const picture = () => screen.getByRole('dialog').querySelector('img');
const gone = () => waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
const open = async (name: string) => {
  await userEvent.click(thumbnail(name));
  return screen.getByRole('dialog');
};

describe('useEntryPhotoViewer', () => {
  afterEach(() => vi.restoreAllMocks());

  it('opens a tapped photo in the viewer among the page’s own photos, at the same address', async () => {
    window.history.replaceState(null, '', '/history');
    renderInEnglish(<Page events={entries} />);
    const steps = window.history.length;
    // Nothing moves or speaks before a tap.
    expect(document.body).toHaveFocus();
    expect(screen.queryByRole('status')).not.toBeInTheDocument();

    // The tap is the page's: the link to the file isn't followed.
    expect(fireEvent.click(thumbnail('Sarah'))).toBe(false);

    const dialog = screen.getByRole('dialog');
    expect(dialog).toHaveAttribute('open');
    expect(picture()).toHaveAttribute('src', '/api/king/photos/p2/full');
    // Three photos on four entries: the entry without one isn't counted.
    expect(screen.getByText('2 of 3')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Next photo' })).toBeEnabled();
    // One step for the browser's Back to close, and no photo id in the address.
    expect(window.history.length).toBe(steps + 1);
    expect(window.history.state).toEqual({ photoViewer: true });
    expect(window.location.pathname).toBe('/history');
  });

  it('keeps the link to the file for a modified click', () => {
    renderInEnglish(<Page events={entries} />);
    const steps = window.history.length;
    const link = thumbnail('Sarah');
    // jsdom would try to follow the link; the test only needs to know the page left the click alone.
    const followed = vi.fn((e: Event) => e.preventDefault());
    link.addEventListener('click', followed);

    for (const modifier of [{ ctrlKey: true }, { metaKey: true }, { shiftKey: true }, { altKey: true }, { button: 1 }]) {
      const click = new MouseEvent('click', { bubbles: true, cancelable: true, ...modifier });
      const prevented = vi.spyOn(click, 'preventDefault');
      fireEvent(link, click);
      // Only the test's own listener stopped it.
      expect(prevented).toHaveBeenCalledTimes(1);
    }

    expect(followed).toHaveBeenCalledTimes(5);
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(window.history.length).toBe(steps);
  });

  it('moves between photos without adding steps, stopping at the ends', async () => {
    renderInEnglish(<Page events={entries} />);
    const dialog = await open('Sarah');
    const steps = window.history.length;

    // jsdom's showModal moves no focus, so the key goes to the dialog by hand.
    fireEvent.keyDown(dialog, { key: 'ArrowRight' });

    expect(picture()).toHaveAttribute('src', '/api/king/photos/p1/full');
    expect(screen.getByText('3 of 3')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Next photo' })).toBeDisabled();
    expect(window.history.length).toBe(steps);
    expect(window.history.state).toEqual({ photoViewer: true });
  });

  it('closes with one step back for Escape’s two events and returns focus to the photo last shown', async () => {
    renderInEnglish(<Page events={entries} />);
    const dialog = await open('Sarah');
    fireEvent.keyDown(dialog, { key: 'ArrowLeft' });
    const back = vi.spyOn(window.history, 'back');

    // A browser's Escape reaches the viewer's keydown and the dialog's cancel: one step back, not two.
    fireEvent.keyDown(dialog, { key: 'Escape' });
    fireEvent(dialog, new Event('cancel', { cancelable: true }));

    await gone();
    expect(back).toHaveBeenCalledTimes(1);
    expect(window.history.state).toBeNull();
    expect(thumbnail('Kael')).toHaveFocus();
  });

  it('opens and closes again after a close', async () => {
    renderInEnglish(<Page events={entries} />);
    await open('Sarah');
    await userEvent.click(screen.getByRole('button', { name: 'Close' }));
    await gone();
    const back = vi.spyOn(window.history, 'back');

    await open('Sunny');
    expect(picture()).toHaveAttribute('src', '/api/king/photos/p1/full');
    await userEvent.click(screen.getByRole('button', { name: 'Close' }));

    await gone();
    expect(back).toHaveBeenCalledTimes(1);
    expect(thumbnail('Sunny')).toHaveFocus();
  });

  it('closes with the browser’s Back', async () => {
    renderInEnglish(<Page events={entries} />);
    await open('Sarah');

    act(() => window.history.back());

    await gone();
    expect(thumbnail('Sarah')).toHaveFocus();
  });

  it('never opens by itself: a mark left by a reload is cleared, and so is one reached with Forward', async () => {
    window.history.replaceState({ photoViewer: true }, '');
    renderInEnglish(<Page events={entries} />);

    expect(window.history.state).toBeNull();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();

    await open('Sarah');
    act(() => window.history.back());
    await gone();
    await act(async () => {
      window.history.forward();
      await new Promise((resolve) => window.addEventListener('popstate', resolve, { once: true }));
    });

    expect(window.history.state).toBeNull();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    // The cleared step is an ordinary one: a photo opens from it and closes with one step back.
    await open('Sunny');
    expect(window.history.state).toEqual({ photoViewer: true });
  });

  it('leaves another step’s state alone, and the focus where it is when a step changes with the viewer closed', async () => {
    window.history.replaceState({ scroll: 120 }, '');
    renderInEnglish(<Page events={entries} />);
    expect(window.history.state).toEqual({ scroll: 120 });

    await open('Sarah');
    await userEvent.click(screen.getByRole('button', { name: 'Close' }));
    await gone();
    expect(window.history.state).toEqual({ scroll: 120 });
    screen.getByRole('heading', { name: 'Entries' }).focus();

    // The app's own navigation announces itself the same way.
    act(() => {
      window.dispatchEvent(new PopStateEvent('popstate'));
    });

    expect(screen.getByRole('heading', { name: 'Entries' })).toHaveFocus();
  });

  it('closes without stepping back when its step is no longer the current one', async () => {
    renderInEnglish(<Page events={entries} />);
    await open('Sarah');
    const back = vi.spyOn(window.history, 'back');

    // Something replaced the viewer's step: a step back now would leave the page.
    window.history.replaceState(null, '');
    await userEvent.click(screen.getByRole('button', { name: 'Close' }));

    await gone();
    expect(back).not.toHaveBeenCalled();
    expect(thumbnail('Sarah')).toHaveFocus();
  });

  it('closes when its photo leaves the list, with focus on the heading when the thumbnail is gone', async () => {
    const { rerender } = renderInEnglish(<Page events={entries} />);
    await open('Sarah');
    const back = vi.spyOn(window.history, 'back');

    // An undo or a hide that was already on its way lands while the viewer is open.
    rerender(<Page events={[kael, noPhoto, sunny]} />);

    // The viewer is gone at once; its step is taken back a moment later, and then the heading has the focus.
    await waitFor(() => expect(screen.getByRole('heading', { name: 'Entries' })).toHaveFocus());
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    expect(back).toHaveBeenCalledTimes(1);
    expect(window.history.state).toBeNull();
  });

  it('keeps showing its photo when the list is loaded again around it', async () => {
    const { rerender } = renderInEnglish(<Page events={entries} />);
    await open('Sarah');
    const back = vi.spyOn(window.history, 'back');

    rerender(<Page events={[seen(9, 'Newcomer', 'p4'), ...entries.map((e) => ({ ...e }))]} />);

    expect(picture()).toHaveAttribute('src', '/api/king/photos/p2/full');
    expect(screen.getByText('3 of 4')).toBeInTheDocument();
    expect(back).not.toHaveBeenCalled();
  });

  it('closes and says so when the photo’s file can’t be loaded, until another photo is opened', async () => {
    renderInEnglish(<Page events={entries} />);
    await open('Sarah');

    // Hidden since the list was loaded: the server answers 404 for the file.
    fireEvent.error(picture()!);

    await gone();
    expect(screen.getByText('That photo isn’t here any more.')).toHaveFocus();
    expect(screen.getByText('That photo isn’t here any more.')).toHaveAttribute('role', 'status');
    expect(screen.getByText('That photo isn’t here any more.')).toHaveAttribute('tabindex', '-1');
    expect(window.history.state).toBeNull();

    await open('Kael');
    expect(screen.queryByText('That photo isn’t here any more.')).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Close' }));
    await gone();
    expect(screen.queryByText('That photo isn’t here any more.')).not.toBeInTheDocument();
    expect(thumbnail('Kael')).toHaveFocus();
  });

  it('past the last photo, asks the page for older entries and moves onto their first photo', async () => {
    const older = [seen(4, 'Nobody', null), seen(3, 'Ezra', 'p0'), seen(2, 'Mira', 'p-1')];
    let land: (events: KingEventView[]) => void = () => {};
    const load = vi.fn(() => new Promise<KingEventView[]>((resolve) => (land = resolve)));
    const { rerender } = renderInEnglish(<Page events={entries} older={{ loading: false, load }} />);
    await open('Sunny');

    expect(screen.getByRole('button', { name: 'Next photo' })).toBeEnabled();
    await userEvent.click(screen.getByRole('button', { name: 'Next photo' }));

    expect(load).toHaveBeenCalledTimes(1);
    rerender(<Page events={entries} older={{ loading: true, load }} />);
    expect(screen.getByText('Loading older photos…')).toBeInTheDocument();
    // Asked once: Next waits while the page loads.
    await userEvent.click(screen.getByRole('button', { name: 'Next photo' }));
    expect(load).toHaveBeenCalledTimes(1);

    rerender(<Page events={[...entries, ...older]} />);
    await act(async () => {
      land(older);
      await Promise.resolve();
    });

    expect(picture()).toHaveAttribute('src', '/api/king/photos/p0/full');
    expect(screen.getByText('4 of 5')).toBeInTheDocument();
  });

  it('stays on the last photo when the older entries have none', async () => {
    const load = vi.fn(async () => [seen(4, 'Nobody', null)]);
    const { rerender } = renderInEnglish(<Page events={entries} older={{ loading: false, load }} />);
    await open('Sunny');

    await userEvent.click(screen.getByRole('button', { name: 'Next photo' }));
    rerender(<Page events={[...entries, seen(4, 'Nobody', null)]} />);

    expect(picture()).toHaveAttribute('src', '/api/king/photos/p1/full');
    expect(screen.getByText('3 of 3')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Next photo' })).toBeDisabled();
  });

  it('leaves a closed viewer closed when older entries land late', async () => {
    let land: (events: KingEventView[]) => void = () => {};
    const load = vi.fn(() => new Promise<KingEventView[]>((resolve) => (land = resolve)));
    const older = [seen(3, 'Ezra', 'p0')];
    const { rerender } = renderInEnglish(<Page events={entries} older={{ loading: false, load }} />);
    await open('Sunny');
    await userEvent.click(screen.getByRole('button', { name: 'Next photo' }));
    await userEvent.click(screen.getByRole('button', { name: 'Close' }));
    await gone();

    rerender(<Page events={[...entries, ...older]} />);
    await act(async () => {
      land(older);
      await Promise.resolve();
    });

    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('doesn’t ask for the neighbours again when the page only re-renders', async () => {
    const fetched: string[] = [];
    vi.stubGlobal(
      'Image',
      class {
        set src(value: string) {
          fetched.push(value);
        }
      },
    );
    const { rerender } = renderInEnglish(<Page events={entries} />);
    await open('Sarah');
    const asked = fetched.length;

    // The app re-renders every 30 seconds so "5 minutes ago" keeps moving.
    rerender(<Page events={entries} />);

    expect(asked).toBe(2);
    expect(fetched).toHaveLength(asked);
    vi.unstubAllGlobals();
  });
});
