import { render, screen } from '@testing-library/react';
import type { ReactElement } from 'react';
import { IntlProvider } from 'react-intl';
import { beforeAll, describe, expect, it } from 'vitest';
import App from '../App';
import { FeedScreen } from '../king/FeedScreen';
import { HomeScreen } from '../king/HomeScreen';
import { LoggedScreen } from '../king/LoggedScreen';
import { MapView } from '../king/MapView';
import { NicknameScreen } from '../king/NicknameScreen';
import { DraftPhoto, LoggedPhoto, type PhotoState } from '../king/PhotoSlot';
import { AboutPage } from '../pages/AboutPage';
import { HabitsSection } from '../pages/HabitsSection';
import { HidePhotoForm } from '../pages/HidePhotoForm';
import { PhotosPage } from '../pages/PhotosPage';
import { PrivacyPage } from '../pages/PrivacyPage';
import { SeenScreen } from '../king/SeenScreen';
import { SpotScreen } from '../king/SpotScreen';
import { CENTER, event, fakeApi, NOW, photo, spot } from '../test/fakeApi';
import { loadCatalog, type Catalog } from './catalogs';

const noop = () => {};
const files = { photo: new Blob(['full']), thumbnail: new Blob(['thumb']), small: new Blob(['small']) };
const draftPhoto = (photo: PhotoState | null) => <DraftPhoto photo={photo} onPick={noop} onRemove={noop} />;
const loggedPhoto = (photo: PhotoState | null, kind: 'fed' | 'seen' = 'seen') => (
  <LoggedPhoto photo={photo} kind={kind} onPick={noop} onRetry={noop} />
);
const status = {
  lastFed: event({ id: 'f', kind: 'fed', foods: ['wet'], reporterName: null, spotName: 'Corner', location: CENTER }),
  lastSeen: event({ id: 's', kind: 'seen', location: CENTER }),
  recent: [
    event({ id: 'f', kind: 'fed', foods: ['wet', 'treats'], spotName: 'Corner', photoId: 'p1' }),
    event({ id: 's', kind: 'seen', location: CENTER }),
  ],
  latestPhoto: photo({ id: 'p2', event: null }),
};

let pseudo: Catalog;
beforeAll(async () => {
  pseudo = await loadCatalog('en-XA');
});

// If this fails with MISSING_TRANSLATION, run `bun run i18n` to regenerate the catalogs.
function renderInPseudoLocale(ui: ReactElement) {
  return render(
    <IntlProvider
      locale="en-XA"
      defaultLocale="en-US"
      messages={pseudo}
      onError={(error) => {
        throw error;
      }}
    >
      {ui}
    </IntlProvider>,
  );
}

describe('pseudo-locale catalog', () => {
  it.each<[string, ReactElement]>([
    ['home', <HomeScreen status={status} spots={[spot('c', 'Corner')]} mapCenter={CENTER} now={NOW} onFed={noop} onSeen={noop} />],
    [
      'feed',
      <FeedScreen
        busy={false}
        spots={[spot('c', 'Corner')]}
        spotId="c"
        draft={{ foods: ['wet'], leftOut: false }}
        photo={draftPhoto(null)}
        onDraft={noop}
        onPickSpot={noop}
        onAddSpot={noop}
        onLog={noop}
        onBack={noop}
      />,
    ],
    ['where seen', <SeenScreen spots={[spot('c', 'Corner')]} mapCenter={CENTER} geolocation={undefined} busy={false} photo={draftPhoto(null)} onLog={noop} onAddSpot={noop} onBack={noop} />],
    ['spots from a feeding', <SpotScreen from="feed" mapCenter={CENTER} geolocation={undefined} busy={false} onAdd={noop} onBack={noop} />],
    ['spots from a sighting', <SpotScreen from="seen" mapCenter={CENTER} geolocation={undefined} busy={false} onAdd={noop} onBack={noop} />],
    [
      'logged fed',
      <LoggedScreen event={event({ kind: 'fed' })} nickname="" undoFailed onUndo={noop} onDone={noop} onChangeName={noop} busy={false} />,
    ],
    [
      'logged seen',
      <LoggedScreen
        event={event({ kind: 'seen' })}
        nickname="Sunny"
        undoFailed={false}
        onUndo={noop}
        onDone={noop}
        onChangeName={noop}
        busy={false}
      />,
    ],
    ['photo can’t be used', draftPhoto({ status: 'unreadable' })],
    ['photo getting ready', draftPhoto({ status: 'reading' })],
    ['photo picked', draftPhoto({ status: 'picked', files })],
    ['photo sending', loggedPhoto({ status: 'sending', files })],
    ['photo added', loggedPhoto({ status: 'added', files })],
    ['photo failed on a sighting', loggedPhoto({ status: 'failed', files })],
    ['photo failed on a feeding', loggedPhoto({ status: 'failed', files }, 'fed')],
    ['photo too late', loggedPhoto({ status: 'tooLate' })],
    [
      'photos',
      <PhotosPage
        api={fakeApi()}
        spots={[]}
        reporterKey="k"
        nickname={null}
        postingAllowed
        onPostingRefused={noop}
        onPhotosChanged={noop}
        resize={async () => files}
      />,
    ],
    ['hiding a photo', <HidePhotoForm onEntry busy={false} onHide={noop} onCancel={noop} />],
    ['name question', <NicknameScreen initialName="" onDone={noop} />],
    ['habits', <HabitsSection api={fakeApi(undefined, { habits: { entries: [{ occurredAt: NOW.toISOString(), kind: 'fed', sawKing: true, foods: ['wet'] }], courts: { 7: [], 30: [{ name: 'Sunny', feedings: 1 }], all: [] } } })} now={NOW} range={30} />],
    ['about', <AboutPage now={NOW} />],
    ['privacy', <PrivacyPage />],
    ['app loading', <App api={fakeApi()} reporterKey="k" now={() => NOW} />],
  ])('translates every message on the %s screen', (_name, ui) => {
    expect(() => renderInPseudoLocale(ui)).not.toThrow();
  });

  it('translates the controls Leaflet draws itself', () => {
    renderInPseudoLocale(<MapView center={CENTER} label="map" />);

    expect(screen.queryByRole('button', { name: 'Zoom in' })).not.toBeInTheDocument();
    expect(screen.getAllByRole('button')).toHaveLength(2);
  });
});
