import { useQuery } from '@tanstack/react-query';
import { Star } from 'lucide-react';
import { useState } from 'react';
import { readTrust, reviewKeys, reviewsApi } from '@/features/reviews/reviewsApi';
import { toNumber } from '@/shared/api/required';
import type { PublicBloggerProfile, Review } from '@/shared/api/types';
import { formatRating, plural } from '@/shared/lib/format';
import { Button, FormAlert } from '@/shared/ui';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';

const REVIEWS = { one: 'отзыв', few: 'отзыва', many: 'отзывов' };
const DEALS = { one: 'выполненная сделка', few: 'выполненные сделки', many: 'выполненных сделок' };
const reviewDate = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric', timeZone: PLATFORM_TIME_ZONE });

/** Короткая строка доверия: «4,8 из 5 — 31 отзыв, 40 выполненных сделок» или «новый на платформе». */
export function TrustLine({ profile }: { profile: PublicBloggerProfile }) {
  const trust = readTrust(profile.trust);
  if (trust.rating === null) {
    return (
      <p className="public__rating">
        {trust.deals > 0 ? `Пока без отзывов, ${plural(trust.deals, DEALS)}` : 'Новый на платформе, сделок пока нет'}
      </p>
    );
  }
  return (
    <p className="public__rating">
      <Star size={16} strokeWidth={1.75} className="public__star" aria-hidden="true" />
      <strong>{formatRating(trust.rating)}</strong> из 5 — {plural(trust.reviews, REVIEWS)}, {plural(trust.deals, DEALS)}
    </p>
  );
}

/**
 * Отзывы компаний по оплаченным заказам. Сначала три последних из профиля, по кнопке — все, по 10.
 * Отзыв можно оставить только после выполненного заказа, поэтому подпись «после сделки» честная.
 */
export function ReviewsSection({ profile }: { profile: PublicBloggerProfile }) {
  const [page, setPage] = useState(0);
  const trust = readTrust(profile.trust);
  const all = useQuery({
    queryKey: reviewKeys.blogger(profile.id, page),
    queryFn: () => reviewsApi.forBlogger(profile.id, page),
    enabled: page > 0,
  });

  if (trust.reviews === 0) {
    return (
      <section className="public__section" aria-labelledby="public-reviews">
        <h2 id="public-reviews">Отзывы</h2>
        <p className="public__muted">
          Отзывов пока нет{trust.deals > 0 ? `, ${plural(trust.deals, DEALS)}` : ''}. Их оставляют компании после
          оплаченного размещения.
        </p>
      </section>
    );
  }

  const items = page === 0 ? profile.latestReviews : (all.data?.items ?? []);
  const total = page === 0 ? trust.reviews : (toNumber(all.data?.total) ?? trust.reviews);
  const pageSize = toNumber(all.data?.pageSize) ?? 10;
  const hasMore = page === 0 ? trust.reviews > profile.latestReviews.length : page * pageSize < total;

  return (
    <section className="public__section" aria-labelledby="public-reviews">
      <h2 id="public-reviews">
        Отзывы компаний <span className="public__count">{trust.reviews}</span>
      </h2>
      <ReviewsSummary rating={trust.rating} reviews={trust.reviews} deals={trust.deals} />
      <p className="public__muted">Только по оплаченным заказам через ПромоБиржу.</p>
      {all.isError && <FormAlert>Не удалось загрузить отзывы. Попробуйте ещё раз.</FormAlert>}
      <ul className="reviews">
        {items.map((review) => (
          <ReviewItem key={review.id} review={review} />
        ))}
      </ul>
      <div className="reviews__more">
        {page > 1 && (
          <Button variant="ghost" onClick={() => setPage(page - 1)}>
            Предыдущие
          </Button>
        )}
        {hasMore && (
          <Button variant="secondary" loading={all.isFetching} loadingLabel="Загружаем отзывы" onClick={() => setPage(page + 1)}>
            {page === 0 ? `Все отзывы (${trust.reviews})` : 'Следующие'}
          </Button>
        )}
      </div>
    </section>
  );
}

/** Итог над списком: та же оценка, что в шапке профиля, — чтобы не листать вверх. */
function ReviewsSummary({ rating, reviews, deals }: { rating: number | null; reviews: number; deals: number }) {
  if (rating === null) return null;
  const filled = Math.round(rating);
  return (
    <div className="reviews-summary">
      <span className="reviews-summary__score">{formatRating(rating)}</span>
      <div className="reviews-summary__details">
        <span className="review__stars" role="img" aria-label={`Средняя оценка ${formatRating(rating)} из 5`}>
          {[1, 2, 3, 4, 5].map((value) => (
            <Star key={value} size={18} strokeWidth={1.75} aria-hidden="true" className={value <= filled ? 'review__star--on' : ''} />
          ))}
        </span>
        <span className="reviews-summary__counts">
          {plural(reviews, REVIEWS)}, {plural(deals, DEALS)}
        </span>
      </div>
    </div>
  );
}

function ReviewItem({ review }: { review: Review }) {
  const rating = toNumber(review.rating) ?? 0;
  return (
    <li className="review">
      <div className="review__head">
        <span className="review__stars" role="img" aria-label={`Оценка ${rating} из 5`}>
          {[1, 2, 3, 4, 5].map((value) => (
            <Star key={value} size={14} strokeWidth={1.75} aria-hidden="true" className={value <= rating ? 'review__star--on' : ''} />
          ))}
        </span>
        <strong>{review.authorName}</strong>
        <time className="public__muted" dateTime={review.createdAt}>
          {reviewDate.format(new Date(review.createdAt))}
        </time>
      </div>
      {review.text ? <p className="review__text">{review.text}</p> : <p className="public__muted">Оценка без текста.</p>}
    </li>
  );
}
