import type { AvailabilityDay, BloggerSummary, DayStatus } from '@/entities';
import { toDateOnly } from '@/shared/lib/date';

/** Демо-данные витрины дизайн-системы. Настоящий каталог — /catalog. */

const addDays = (from: Date, days: number) => new Date(from.getFullYear(), from.getMonth(), from.getDate() + days);

const WEEK: DayStatus[] = ['booked', 'free', 'free', 'hot', 'booked', 'free', 'booked'];

/** Неделя блогера, начиная с завтрашнего дня. */
export function demoWeek(today: Date = new Date()): AvailabilityDay[] {
  return WEEK.map((status, i) => {
    const date = toDateOnly(addDays(today, i + 1));
    return status === 'hot'
      ? { date, status, discountPercent: 20, hotPrice: { amount: '96000000', currency: 'UZS' } }
      : { date, status };
  });
}

export function demoBloggers(today: Date = new Date()): BloggerSummary[] {
  const day = (offset: number) => toDateOnly(addDays(today, offset));
  return [
    {
      id: 'dilnoza',
      city: 'Ташкент',
      ownershipVerified: true,
      statsPeriodDays: 30,
      priceTerms: 'закреп 24 ч, не удалять 7 дней',
      name: 'Дилноза Каримова',
      niche: 'Кафе и рецепты',
      subscribers: 48000,
      avgViews: 12400,
      verification: 'verified',
      rating: { value: 4.8, reviews: 31 },
      dealsCount: 27,
      price: { amount: '120000000', currency: 'UZS' },
      nearestFreeDate: day(2),
    },
    {
      id: 'nigora',
      city: 'Самарканд',
      ownershipVerified: true,
      statsPeriodDays: 30,
      priceTerms: 'не удалять 7 дней',
      name: 'Нигора Рахимова',
      niche: 'Семья и дети',
      subscribers: 92000,
      avgViews: 21300,
      verification: 'deals',
      rating: { value: 4.9, reviews: 64 },
      dealsCount: 58,
      price: { amount: '190000000', currency: 'UZS' },
      nearestFreeDate: day(4),
    },
    {
      id: 'shahzod',
      city: 'Ташкент',
      ownershipVerified: false,
      statsPeriodDays: 30,
      priceTerms: null,
      name: 'Шахзод Алиев',
      niche: 'Стритфуд и чайханы',
      subscribers: 21000,
      avgViews: 6800,
      verification: 'declared',
      rating: null,
      dealsCount: 0,
      price: { amount: '65000000', currency: 'UZS' },
      nearestFreeDate: day(1),
    },
  ];
}
