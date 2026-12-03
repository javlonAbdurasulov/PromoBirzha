import type { Money } from '@/shared/money/formatMoney';

/**
 * Модель строки каталога для интерфейса. Пока API каталога нет (фаза 2), это демо-модель витрины.
 * В фазе 2 данные придут из сгенерированного клиента OpenAPI и будут переложены в эту модель.
 */

/** Насколько можно доверять цифре охвата. Порядок — от слабого к сильному. */
export type StatsVerification = 'declared' | 'screenshots' | 'verified' | 'deals';

export interface BloggerSummary {
  id: string;
  name: string;
  /** Короткая ниша для каталога: «Кафе и рецепты». */
  niche: string;
  subscribers: number;
  /** Средние просмотры одного поста за последние 30 дней. */
  avgViews: number;
  verification: StatsVerification;
  /** null — у блогера ещё нет отзывов по сделкам. */
  rating: { value: number; reviews: number } | null;
  dealsCount: number;
  /** Цена формата, выбранного в фильтре каталога. */
  price: Money;
  /** Ближайшая свободная дата (DateOnly). null — свободных дат в выбранном периоде нет. */
  nearestFreeDate: string | null;
}
