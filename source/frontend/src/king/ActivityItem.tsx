import type { ReactNode, Ref } from 'react';
import { isPlainClick } from '../routing/routes';
import { defineMessages, FormattedMessage, useIntl, type NoMessageValues } from 'react-intl';
import { photoUrl, type KingEventView, type SpotView } from './api';
import { BowlIcon, EyeIcon } from './icons';
import { common, entryPhotoAlt, foodMessage, placeOf } from './messages';

type Values = { fedBy: { name: string }; seenBy: { name: string }; leftOut: NoMessageValues };

const m = defineMessages<Values>({
  fedBy: { id: 'home.fedBy', defaultMessage: 'Fed by {name}', description: 'Activity item; {name} is who fed King' },
  seenBy: { id: 'home.seenBy', defaultMessage: 'Seen by {name}', description: 'Activity item; {name} is who saw King' },
  leftOut: {
    id: 'activity.leftOut',
    defaultMessage: 'left food out',
    description: 'Activity detail for a feeding where the feeder only left food out and didn’t see King',
  },
});

type Props = {
  event: KingEventView;
  spots: SpotView[];
  time: string;
  ref?: Ref<HTMLLIElement>;
  /** Undo on one's own recent entry, an admin's buttons: on their own row under the entry. */
  actions?: ReactNode;
  /** A plain tap on the entry's photo opens the page's viewer (`useEntryPhotoViewer`); without it the photo is only a link. */
  onOpenPhoto?: (photoId: string) => void;
  photoRef?: Ref<HTMLAnchorElement>;
};

type ThumbnailProps = { id: string; description: string; onOpen?: (photoId: string) => void; ref?: Ref<HTMLAnchorElement> };

// Browsers never show alt text on hover; the title does, on devices that hover (same text, so it isn't read twice).
// A link to the full size either way: it works without JavaScript, in a new tab and from the long-press menu.
function PhotoThumbnail({ id, description, onOpen, ref }: ThumbnailProps) {
  return (
    <a
      ref={ref}
      href={photoUrl(id, 'full')}
      className="activity-photo"
      onClick={(e) => {
        if (!onOpen || !isPlainClick(e)) return;
        e.preventDefault();
        onOpen(id);
      }}
    >
      <img src={photoUrl(id, 'small')} alt={description} title={description} loading="lazy" className="activity-photo-image" />
    </a>
  );
}

/** One line of activity, on Home (Lately) and the history page: who, what, where, when. */
export function ActivityItem({ event: e, spots, time, ref, actions, onOpenPhoto, photoRef }: Props) {
  const intl = useIntl();
  const name = e.reporterName ?? intl.formatMessage(common.aNeighbor);
  // "Wet food and Treats · at Corner · left food out": whichever parts the entry has.
  const detail = [
    e.foods.length > 0 && intl.formatList(e.foods.map((f) => intl.formatMessage(foodMessage(f)))),
    placeOf(intl, e, spots),
    !e.sawKing && intl.formatMessage(m.leftOut),
  ]
    .filter(Boolean)
    .join(' · ');

  return (
    <li ref={ref} tabIndex={ref ? -1 : undefined} className="activity-item">
      <span className={`activity-icon ${e.kind === 'fed' ? 'bg-secondary text-secondary-content' : 'bg-primary text-primary-content'}`}>
        {e.kind === 'fed' ? <BowlIcon /> : <EyeIcon />}
      </span>
      <span className="activity-text">
        <strong>
          {e.kind === 'fed' ? <FormattedMessage {...m.fedBy} values={{ name }} /> : <FormattedMessage {...m.seenBy} values={{ name }} />}
        </strong>
        {detail && <span className="activity-detail">{detail}</span>}
      </span>
      {e.photoId && <PhotoThumbnail id={e.photoId} description={entryPhotoAlt(intl, e, spots)} onOpen={onOpenPhoto} ref={photoRef} />}
      <span className="activity-time">{time}</span>
      {actions && <div className="activity-actions">{actions}</div>}
    </li>
  );
}
