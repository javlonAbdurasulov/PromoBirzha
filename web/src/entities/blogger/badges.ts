import type { BadgeCode, LevelCode } from '@/shared/api/types';

/**
 * Значки и уровни (ADR 0028). У каждого — правило простыми словами: человек должен понимать,
 * за что значок и сколько осталось (docs/blogger-info-principles.md).
 */
export const BADGES: Record<BadgeCode, { label: string; rule: string }> = {
  firstDeal: { label: 'Первая сделка', rule: 'Завершите первую сделку через сайт.' },
  tenDeals: { label: '10 сделок', rule: 'Десять завершённых сделок через сайт.' },
  fiftyDeals: { label: '50 сделок', rule: 'Пятьдесят завершённых сделок через сайт.' },
  reliable: { label: 'Надёжный', rule: 'Не меньше 5 завершённых сделок и ни одного спора за последние 180 дней.' },
  fastResponder: {
    label: 'Быстро отвечает',
    rule: 'За последние 90 дней ответил хотя бы на 3 заявки и обычно отвечает быстрее чем за 6 часов.',
  },
  verifiedAccount: { label: 'Аккаунт подтверждён', rule: 'Модератор проверил, что аккаунт площадки ваш.' },
};

/** Значки, которые видит заказчик в каталоге и профиле. */
export const PUBLIC_BADGES: readonly BadgeCode[] = ['reliable', 'fastResponder'];

export const LEVELS: Record<LevelCode, { label: string; rule: string }> = {
  newcomer: { label: 'Новичок', rule: 'Меньше 3 завершённых сделок.' },
  experienced: { label: 'Опытный', rule: 'От 3 завершённых сделок.' },
  pro: { label: 'Профи', rule: 'От 15 завершённых сделок и рейтинг от 4,5 по 5 и больше отзывам.' },
};

/** «25 мин», «2 ч», «1 ч 30 мин» — обычное время ответа. */
export function responseTimeText(minutes: number): string {
  if (minutes < 1) return 'меньше минуты';
  if (minutes < 60) return `${Math.round(minutes)} мин`;
  const hours = Math.floor(minutes / 60);
  const rest = Math.round(minutes % 60);
  return rest === 0 ? `${hours} ч` : `${hours} ч ${rest} мин`;
}
