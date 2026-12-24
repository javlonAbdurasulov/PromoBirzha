import { toNumber } from '@/shared/api/required';
import type { ChannelStats, PriceInfo, PlatformCode } from '@/shared/api/types';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';
import { formatCompact, plural, compactWord } from '@/shared/lib/format';
import { formatPrice } from '@/shared/money/formatMoney';
import { formatLabel } from './labels';

const SUBSCRIBERS = { one: 'подписчик', few: 'подписчика', many: 'подписчиков' };
const VIEWS = { one: 'просмотр', few: 'просмотра', many: 'просмотров' };
const POSTS = { one: 'публикации', few: 'публикациям', many: 'публикациям' };
const DAYS = { one: 'день', few: 'дня', many: 'дней' };

export function subscribersText(stats: Pick<ChannelStats, 'subscribers'>): string {
  const count = toNumber(stats.subscribers) ?? 0;
  return `${formatCompact(count)} ${compactWord(count, SUBSCRIBERS)}`;
}

const statsDay = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric', timeZone: PLATFORM_TIME_ZONE });

/** Через сколько дней цифры считаются старыми: заказчик видит пометку, блогер — просьбу обновить. */
export const STATS_STALE_DAYS = 30;

/** «Цифры на 10 декабря 2026 г.» — на какое число блогер указал подписчиков и просмотры. */
export function statsDateText(stats: ChannelStats): string {
  return `Цифры на ${statsDay.format(new Date(stats.statsUpdatedAt))}`;
}

/** Цифрам больше {@link STATS_STALE_DAYS} дней. */
export function statsAreStale(stats: ChannelStats, now: Date = new Date()): boolean {
  const updated = new Date(stats.statsUpdatedAt).getTime();
  return Number.isFinite(updated) && now.getTime() - updated > STATS_STALE_DAYS * 24 * 60 * 60 * 1000;
}

/** «≈ 12 тыс. просмотров» — коротко; период — отдельной строкой ниже. */
export function viewsText(stats: ChannelStats): string | null {
  const views = toNumber(stats.averageViews);
  return views === null ? null : `≈ ${formatCompact(views)} ${compactWord(views, VIEWS)}`;
}

/** «в среднем на публикацию за 30 дней, по 18 публикациям» — что значит цифра просмотров. */
export function viewsPeriodText(stats: ChannelStats): string | null {
  const days = toNumber(stats.statsPeriodDays);
  const posts = toNumber(stats.statsPostsCount);
  if (days === null || posts === null) return null;
  return `в среднем на публикацию за ${plural(days, DAYS)}, по ${plural(posts, POSTS)}`;
}

/**
 * «Пост в канале, закреп 24 ч, не удалять 7 дней» — цена всегда с форматом и условиями.
 * 0 часов — без закрепа (не пишем), 0 дней — «не удалять никогда».
 */
export function priceTerms(platform: PlatformCode, price: PriceInfo): string {
  const parts = [formatLabel(platform, price.format)];
  const pin = toNumber(price.pinHours);
  const keep = toNumber(price.keepDays);
  if (pin) parts.push(`закреп ${pin} ч`);
  if (keep !== null) parts.push(keepText(keep));
  if (price.note) parts.push(price.note);
  const daily = toNumber(price.dailyLimit) ?? 1;
  if (daily > 1) parts.push(`до ${daily} в день`);
  if (price.cash) parts.push(`из цены ${formatPrice(price.cash)} наличными`);
  return parts.join(', ');
}

/** Сколько компания платит через сайт при заказе: полная цена без наличной части. */
export const priceOnline = (price: PriceInfo) => price.online ?? price.price;

export const priceAmount = (price: PriceInfo) => formatPrice(price.price);

/** «не удалять 7 дней» или, при 0, «не удалять никогда». */
export function keepText(days: number): string {
  return days === 0 ? 'не удалять никогда' : `не удалять ${plural(days, DAYS)}`;
}
