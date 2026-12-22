import { api } from '@/shared/api/client';
import { required, toNumber } from '@/shared/api/required';
import type { ReviewsPage, Trust } from '@/shared/api/types';

export const reviewKeys = {
  blogger: (profileId: string, page: number) => ['reviews', profileId, page] as const,
  company: (profileId: string, page: number) => ['reviews', 'company', profileId, page] as const,
};

export const reviewsApi = {
  forBlogger: async (profileId: string, page: number): Promise<ReviewsPage> =>
    required((await api.GET('/api/bloggers/{profileId}/reviews', { params: { path: { profileId }, query: { page } } })).data),

  forCompany: async (profileId: string, page: number): Promise<ReviewsPage> =>
    required((await api.GET('/api/companies/{profileId}/reviews', { params: { path: { profileId }, query: { page } } })).data),
};

/** Рейтинг из контракта: число или null («новый на платформе»), без строк из ASP.NET. */
export function readTrust(trust: Trust): { rating: number | null; reviews: number; deals: number } {
  return {
    rating: toNumber(trust.rating),
    reviews: toNumber(trust.reviews) ?? 0,
    deals: toNumber(trust.completedDeals) ?? 0,
  };
}
