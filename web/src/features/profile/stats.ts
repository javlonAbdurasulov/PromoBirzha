import { toNumber } from '@/shared/api/required';
import type { ChannelStats, PriceInfo, PlatformCode } from '@/shared/api/types';
import { formatCompact, plural, pluralWord } from '@/shared/lib/format';
import { formatMoney } from '@/shared/money/formatMoney';
import { formatLabel } from './labels';

const SUBSCRIBERS = { one: 'подписчик', few: 'подписчика', many: 'подписчиков' };
const VIEWS = { one: 'просмотр', few: 'просмотра', many: 'просмотров' };
const POSTS = { one: 'публикации', few: 'публикациям', many: 'публикациям' };
const DAYS = { one: 'день', few: 'дня', many: 'дней' };

export function subscribersText(stats: ChannelStats): string {
  const count = toNumber(stats.subscribers) ?? 0;
  return `${formatCompact(count)} ${pluralWord(count, SUBSCRIBERS)}`;
}

/** «≈ 12 тыс. просмотров» — коротко; период — отдельной строкой ниже. */
export function viewsText(stats: ChannelStats): string | null {
  const views = toNumber(stats.averageViews);
  return views === null ? null : `≈ ${formatCompact(views)} ${pluralWord(views, VIEWS)}`;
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
  if (price.cash) parts.push(`из цены ${formatMoney(price.cash)} наличными`);
  return parts.join(', ');
}

/** Сколько компания платит через сайт при заказе: полная цена без наличной части. */
export const priceOnline = (price: PriceInfo) => price.online ?? price.price;

export const priceAmount = (price: PriceInfo) => formatMoney(price.price);

/** «не удалять 7 дней» или, при 0, «не удалять никогда». */
export function keepText(days: number): string {
  return days === 0 ? 'не удалять никогда' : `не удалять ${plural(days, DAYS)}`;
}
