import type { Status } from '@/features/tasks/taskText';
import { toNumber } from '@/shared/api/required';
import type { Offer, OfferKind } from '@/shared/api/types';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';
import { plural } from '@/shared/lib/format';

export const KINDS: { code: OfferKind; label: string; about: string }[] = [
  { code: 'post', label: 'Обычная реклама', about: 'Пост, сторис или ролик на площадке блогера.' },
  { code: 'ambassador', label: 'Амбассадорство', about: 'Блогер представляет бренд несколько месяцев: пользуется, показывает, рассказывает.' },
  { code: 'videoIntegration', label: 'Интеграция в видео', about: 'Рассказ о вас внутри ролика блогера.' },
  { code: 'banner', label: 'Баннер', about: 'Картинка или ссылка в шапке, описании или закрепе аккаунта.' },
];

export const kindLabel = (kind: OfferKind) => KINDS.find((item) => item.code === kind)?.label ?? kind;

const NEW_MESSAGES = { one: 'новое сообщение', few: 'новых сообщения', many: 'новых сообщений' };
const day = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', timeZone: PLATFORM_TIME_ZONE });

/** «5 января» — день по Ташкенту. */
export const offerDay = (iso: string) => day.format(new Date(iso));

/** Блогер в списках и переписке — @аккаунт, а не имя. */
export const bloggerName = (offer: Offer) => (offer.blogger.handle ? `@${offer.blogger.handle}` : offer.blogger.displayName);

/** Что с предложением — глазами того, кто смотрит. */
export function offerStatus(offer: Offer): Status {
  const blogger = offer.viewerSide === 'blogger';
  const unread = toNumber(offer.unread) ?? 0;
  if (unread > 0) return { tone: 'mine', label: plural(unread, NEW_MESSAGES) };
  switch (offer.state) {
    case 'sent':
      return blogger ? { tone: 'mine', label: 'Ждёт вашего ответа' } : { tone: 'theirs', label: 'Ждём ответа' };
    case 'interested':
      return { tone: 'done', label: blogger ? 'Вы на связи' : 'Блогеру интересно' };
    case 'declined':
      return { tone: 'closed', label: blogger ? 'Вы отклонили' : 'Не подошло' };
    case 'withdrawn':
      return { tone: 'closed', label: 'Вы забрали' };
    case 'closed':
      return { tone: 'closed', label: 'Разговор завершён' };
    case 'expired':
      return { tone: 'closed', label: blogger ? 'Срок ответа вышел' : 'Блогер не ответил' };
  }
}

export const isOpen = (offer: Offer) => offer.state === 'sent' || offer.state === 'interested';
