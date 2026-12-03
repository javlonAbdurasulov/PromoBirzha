import { Star } from 'lucide-react';
import { formatDayMonthShort } from '@/shared/lib/date';
import { formatCompact, formatRating, plural } from '@/shared/lib/format';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button } from '@/shared/ui';
import type { BloggerSummary } from './types';
import { VerificationBadge } from './VerificationBadge';
import './blogger.css';

const REVIEWS = { one: 'отзыв', few: 'отзыва', many: 'отзывов' };

function initials(name: string): string {
  return name
    .split(/\s+/)
    .slice(0, 2)
    .map((part) => part.charAt(0).toUpperCase())
    .join('');
}

export interface BloggerRowProps {
  blogger: BloggerSummary;
  onChooseDate: (blogger: BloggerSummary) => void;
}

/**
 * Строка каталога: один блогер на строку, три блока — кто, охват, цена и действие.
 * Правила: docs/blogger-info-principles.md.
 */
export function BloggerRow({ blogger, onChooseDate }: BloggerRowProps) {
  const headingId = `blogger-${blogger.id}`;

  return (
    <article className="blogger-row" aria-labelledby={headingId}>
      <div className="blogger-row__who">
        <span className={`blogger-row__avatar blogger-row__avatar--${blogger.verification}`} aria-hidden="true">
          {initials(blogger.name)}
        </span>
        <div className="blogger-row__identity">
          <h3 id={headingId} className="blogger-row__name">
            {blogger.name}
          </h3>
          <p className="blogger-row__meta">
            {blogger.niche}, {formatCompact(blogger.subscribers)} подписчиков
          </p>
          <p className="blogger-row__trust">
            {blogger.rating ? (
              <>
                <strong>{formatRating(blogger.rating.value)}</strong>
                <Star size={14} strokeWidth={1.75} className="blogger-row__star" aria-hidden="true" />
                {plural(blogger.rating.reviews, REVIEWS)}
              </>
            ) : (
              `Новый на платформе, ${plural(blogger.dealsCount, { one: 'сделка', few: 'сделки', many: 'сделок' })}`
            )}
          </p>
        </div>
      </div>

      <div className="blogger-row__reach">
        <p className="blogger-row__views">≈ {formatCompact(blogger.avgViews, 0)} просмотров</p>
        <VerificationBadge level={blogger.verification} />
      </div>

      <div className="blogger-row__offer">
        <p className="blogger-row__price">{formatMoney(blogger.price)}</p>
        <p className="blogger-row__date">
          {blogger.nearestFreeDate ? `свободно с ${formatDayMonthShort(blogger.nearestFreeDate)}` : 'нет свободных дат'}
        </p>
        <Button onClick={() => onChooseDate(blogger)} disabled={!blogger.nearestFreeDate}>
          Выбрать дату
        </Button>
      </div>
    </article>
  );
}
