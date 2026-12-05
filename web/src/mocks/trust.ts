import type { components } from '@/shared/api/schema';

/**
 * Отзывы и сделки для заглушек: общий для профилей, каталога и заказов источник,
 * чтобы рейтинг в профиле и каталоге совпадал с тем, что оставили в заказах.
 */
type S = components['schemas'];

interface MockReview {
  id: string;
  orderId: string;
  side: 'company' | 'blogger';
  targetProfileId: string;
  authorName: string;
  rating: number;
  text: string | null;
  createdAt: string;
}

let reviews: MockReview[] = [];
let deals = new Map<string, number>();
let counter = 0;

export function resetTrustMocks(): void {
  reviews = [];
  deals = new Map();
  counter = 0;
}

export function recordDeal(bloggerProfileId: string): void {
  deals.set(bloggerProfileId, (deals.get(bloggerProfileId) ?? 0) + 1);
}

export function hasReview(orderId: string, side: 'company' | 'blogger'): boolean {
  return reviews.some((r) => r.orderId === orderId && r.side === side);
}

export function addReview(review: Omit<MockReview, 'id' | 'createdAt'>): S['ReviewResponse'] {
  const saved: MockReview = {
    ...review,
    id: `0190f7a4-7777-7000-8000-${String(++counter).padStart(12, '0')}`,
    createdAt: new Date(Date.now() - counter).toISOString(),
  };
  reviews.unshift(saved);
  return toResponse(saved);
}

const toResponse = (r: MockReview): S['ReviewResponse'] => ({
  id: r.id,
  rating: r.rating,
  text: r.text,
  authorName: r.authorName,
  createdAt: r.createdAt,
});

const aboutBlogger = (profileId: string) => reviews.filter((r) => r.side === 'company' && r.targetProfileId === profileId);

export function trustFor(profileId: string): S['TrustResponse'] {
  const list = aboutBlogger(profileId);
  const average = list.length === 0 ? null : Math.round((list.reduce((sum, r) => sum + r.rating, 0) / list.length) * 10) / 10;
  return { rating: average, reviews: list.length, completedDeals: deals.get(profileId) ?? 0 };
}

export const latestFor = (profileId: string, take = 3) => aboutBlogger(profileId).slice(0, take).map(toResponse);

export function reviewsPage(profileId: string, page: number): S['ReviewsPageResponse'] {
  const list = aboutBlogger(profileId);
  return { trust: trustFor(profileId), items: list.slice((page - 1) * 10, page * 10).map(toResponse), total: list.length, page, pageSize: 10 };
}

/** Для тестов и демо: у блогера уже есть отзывы компаний (оценки по порядку, новые первыми). */
export function mockReviews(profileId: string, ratings: number[], text = 'Пост вышел вовремя, всё по задаче.'): void {
  ratings.forEach((rating, index) => {
    recordDeal(profileId);
    addReview({ orderId: `review-order-${profileId}-${index}`, side: 'company', targetProfileId: profileId, authorName: `Компания ${index + 1}`, rating, text });
  });
}
