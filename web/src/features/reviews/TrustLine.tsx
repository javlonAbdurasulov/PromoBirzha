import { Star } from 'lucide-react';
import type { Trust } from '@/shared/api/types';
import { formatRating, plural } from '@/shared/lib/format';
import { readTrust } from './reviewsApi';
import { DEALS, REVIEWS } from './trustWords';
import './trust.css';

/** Короткая строка доверия к блогеру или компании: «4,8 из 5 — 31 отзыв, 40 выполненных сделок» или «новый на платформе». */
export function TrustLine({ trust: source, newcomer = 'Новый на платформе' }: { trust: Trust; newcomer?: string }) {
  const trust = readTrust(source);
  if (trust.rating === null) {
    return (
      <span className="trust-line">
        {trust.deals > 0 ? `Пока без отзывов, ${plural(trust.deals, DEALS)}` : `${newcomer}, сделок пока нет`}
      </span>
    );
  }
  return (
    <span className="trust-line">
      <Star size={16} strokeWidth={1.75} className="trust-line__star" aria-hidden="true" />
      <strong>{formatRating(trust.rating)}</strong> из 5 — {plural(trust.reviews, REVIEWS)}, {plural(trust.deals, DEALS)}
    </span>
  );
}
