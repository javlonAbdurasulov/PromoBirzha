import type { BadgeCode } from '@/shared/api/types';
import type { Money } from '@/shared/money/formatMoney';

/**
 * Модель строки каталога для интерфейса. Ответ API (CatalogItem) перекладывается в неё в features/catalog,
 * чтобы строку можно было показывать и на витрине, и в каталоге.
 */

/** Насколько можно доверять цифре охвата. Порядок — от слабого к сильному. */
export type StatsVerification = 'declared' | 'screenshots' | 'verified' | 'deals';

export interface BloggerSummary {
  id: string;
  name: string;
  /** Короткая ниша для каталога: «Кафе и рецепты». */
  niche: string;
  city: string | null;
  subscribers: number;
  /** Средние просмотры одной публикации. null — блогер их не указал. */
  avgViews: number | null;
  /** За сколько дней посчитаны просмотры. В каталоге период общий — 30 дней; другой пишем рядом с цифрой. */
  statsPeriodDays: number | null;
  verification: StatsVerification;
  /** Модератор подтвердил, что аккаунт принадлежит блогеру. */
  ownershipVerified: boolean;
  /** null — у блогера ещё нет отзывов по сделкам. */
  rating: { value: number; reviews: number } | null;
  dealsCount: number;
  /** Цена формата, выбранного в фильтре каталога. null — цен сейчас нет (бывает в «Моих блогерах»). */
  price: Money | null;
  /** Условия цены коротко: «закреп 24 ч, не удалять 7 дней». */
  priceTerms: string | null;
  /** Ближайшая свободная дата (DateOnly). null — свободных дат нет. */
  nearestFreeDate: string | null;
  /** Фото профиля. Нет — показываем инициалы. */
  avatarUrl?: string | null;
  /** Значки для заказчика: «Надёжный», «Быстро отвечает» (ADR 0028). */
  badges?: readonly BadgeCode[];
}
