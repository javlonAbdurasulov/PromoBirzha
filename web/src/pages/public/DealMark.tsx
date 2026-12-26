import { BadgeCheck } from 'lucide-react';
import type { PortfolioItem } from '@/shared/api/types';

const monthYear = new Intl.DateTimeFormat('ru-RU', { month: 'long', year: 'numeric' });

/** «Сделка через сайт, ноябрь 2026» — только у работ из завершённых заказов. */
export function DealMark({ item }: { item: PortfolioItem }) {
  if (!item.fromDeal) return null;
  return (
    <p className="public-work__deal">
      <BadgeCheck size={14} strokeWidth={2} aria-hidden="true" />
      Сделка через сайт{item.dealOn ? `, ${monthYear.format(new Date(`${item.dealOn}T12:00:00`)).replace(' г.', '')}` : ''}
    </p>
  );
}
