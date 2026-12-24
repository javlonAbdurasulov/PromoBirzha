import { ShieldCheck, Star } from 'lucide-react';
import type { ReactNode } from 'react';
import { formatDayMonthShort } from '@/shared/lib/date';
import { compactWord, formatCompact, formatRating, initials, plural } from '@/shared/lib/format';
import { formatPrice } from '@/shared/money/formatMoney';
import { BadgeChips } from './BadgeChips';
import type { BloggerSummary } from './types';
import { VerificationBadge } from './VerificationBadge';
import './blogger.css';

const REVIEWS = { one: 'отзыв', few: 'отзыва', many: 'отзывов' };
const DEALS = { one: 'сделка', few: 'сделки', many: 'сделок' };
const SUBSCRIBERS = { one: 'подписчик', few: 'подписчика', many: 'подписчиков' };
const VIEWS = { one: 'просмотр', few: 'просмотра', many: 'просмотров' };
const DAYS = { one: 'день', few: 'дня', many: 'дней' };

/** Период, о котором договорились на весь список. Другой период пишем у цифры, чтобы не сравнивать разное. */
export const CATALOG_STATS_PERIOD = 30;

export interface BloggerRowProps {
  blogger: BloggerSummary;
  /** Действие справа: ссылка на профиль, выбор даты. */
  action: ReactNode;
  /** Уровень заголовка с именем: в каталоге под h1 страницы идут h2. */
  headingLevel?: 2 | 3;
  /** Строка о ваших отношениях с блогером: «2 сделки с вами». */
  note?: string | undefined;
}

/**
 * Строка каталога: один блогер на строку, три блока — кто, охват, цена и действие.
 * Правила: docs/blogger-info-principles.md.
 */
export function BloggerRow({ blogger, action, headingLevel = 3, note }: BloggerRowProps) {
  const headingId = `blogger-${blogger.id}`;
  const Heading = headingLevel === 2 ? 'h2' : 'h3';
  const period = blogger.statsPeriodDays;

  return (
    <article className="blogger-row" aria-labelledby={headingId}>
      <div className="blogger-row__who">
        <span className={`blogger-row__avatar blogger-row__avatar--${blogger.verification}`} aria-hidden="true">
          {blogger.avatarUrl ? <img src={blogger.avatarUrl} alt="" loading="lazy" /> : initials(blogger.name.replace(/^@/, ''))}
        </span>
        <div className="blogger-row__identity">
          <Heading id={headingId} className="blogger-row__name">
            {blogger.name}
            {blogger.ownershipVerified && (
              <span className="blogger-row__owner" title="Модератор подтвердил, что аккаунт принадлежит блогеру">
                <ShieldCheck size={15} strokeWidth={2} aria-hidden="true" />
                <span className="visually-hidden">, аккаунт подтверждён</span>
              </span>
            )}
          </Heading>
          <p className="blogger-row__meta">
            {[blogger.niche, blogger.city].filter(Boolean).join(', ')}, {formatCompact(blogger.subscribers)}{' '}
            {compactWord(blogger.subscribers, SUBSCRIBERS)}
          </p>
          <p className="blogger-row__trust">
            {blogger.rating ? (
              <>
                <strong>{formatRating(blogger.rating.value)}</strong>
                <Star size={14} strokeWidth={1.75} className="blogger-row__star" aria-hidden="true" />
                {plural(blogger.rating.reviews, REVIEWS)}, {plural(blogger.dealsCount, DEALS)}
              </>
            ) : blogger.dealsCount > 0 ? (
              `Пока без отзывов, ${plural(blogger.dealsCount, DEALS)}`
            ) : (
              `Новый на платформе, ${plural(blogger.dealsCount, DEALS)}`
            )}
          </p>
          {note && <p className="blogger-row__meta">{note}</p>}
          <BadgeChips badges={blogger.badges} className="blogger-row__badges" />
        </div>
      </div>

      <div className="blogger-row__reach">
        {blogger.avgViews === null ? (
          <p className="blogger-row__no-views">Просмотры не указаны</p>
        ) : (
          <>
            <p className="blogger-row__views">
              ≈ {formatCompact(blogger.avgViews, 0)} {compactWord(blogger.avgViews, VIEWS)}
            </p>
            {period !== null && period !== CATALOG_STATS_PERIOD && (
              <p className="blogger-row__period">в среднем за {plural(period, DAYS)}</p>
            )}
            <VerificationBadge level={blogger.verification} />
          </>
        )}
      </div>

      <div className="blogger-row__offer">
        <p className="blogger-row__price">{blogger.price ? formatPrice(blogger.price) : 'Цены не указаны'}</p>
        {blogger.priceTerms && <p className="blogger-row__terms">{blogger.priceTerms}</p>}
        <p className="blogger-row__date">
          {blogger.nearestFreeDate ? `свободно с ${formatDayMonthShort(blogger.nearestFreeDate)}` : 'нет свободных дат'}
        </p>
        <div className="blogger-row__action">{action}</div>
      </div>
    </article>
  );
}
