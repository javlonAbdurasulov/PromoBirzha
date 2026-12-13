import type { QueryClient } from '@tanstack/react-query';
import type { BloggerSummary } from '@/entities';
import { priceTerms } from '@/features/profile/stats';
import { readTrust } from '@/features/reviews/reviewsApi';
import { api } from '@/shared/api/client';
import { required, toNumber } from '@/shared/api/required';
import type { components } from '@/shared/api/schema';
import type { CatalogApiQuery } from './catalogFilters';

type Schemas = components['schemas'];
export type CatalogPage = Schemas['CatalogPageResponse'];
export type CatalogItem = Schemas['CatalogItemResponse'];
export type CatalogFacets = Schemas['CatalogFacetsResponse'];

export const catalogKeys = {
  all: ['catalog'] as const,
  searches: ['catalog', 'search'] as const,
  search: (query: CatalogApiQuery) => ['catalog', 'search', query] as const,
  facets: (platform: string) => ['catalog', 'facets', platform] as const,
};

export const catalogApi = {
  /** prefetch — страницу грузим заранее, человек её ещё не видит: сервер не считает это показом в поиске (ADR 0028). */
  search: async (query: CatalogApiQuery, signal?: AbortSignal, prefetch = false): Promise<CatalogPage> =>
    required(
      (await api.GET('/api/catalog/bloggers', { params: { query }, signal: signal ?? null, ...(prefetch && { headers: { 'X-Prefetch': '1' } }) }))
        .data,
    ),

  facets: async (platform: string, signal?: AbortSignal): Promise<CatalogFacets> =>
    required((await api.GET('/api/catalog/facets', { params: { query: { platform } }, signal: signal ?? null })).data),
};

/**
 * Строка API → строка интерфейса. Рейтинг — только вместе с числом отзывов; без отзывов — null («новый на платформе»).
 * Условия цены — без названия формата: формат один на весь список и написан над ним.
 */
export function toSummary(item: CatalogItem): BloggerSummary {
  const trust = readTrust(item.trust);
  const terms = priceTerms(item.channel.platform, item.price).split(', ').slice(1).join(', ');
  return {
    id: item.profileId,
    // В каталоге блогер — аккаунт, который продаётся на выбранной площадке; имя и фамилия — в профиле.
    name: `@${item.channel.handle}`,
    niche: item.niche,
    city: item.city,
    subscribers: toNumber(item.channel.subscribers) ?? 0,
    avgViews: toNumber(item.channel.averageViews),
    statsPeriodDays: toNumber(item.channel.statsPeriodDays),
    verification: item.channel.statsLevel,
    ownershipVerified: item.channel.ownershipVerified,
    rating: trust.rating === null ? null : { value: trust.rating, reviews: trust.reviews },
    dealsCount: trust.deals,
    price: item.price.price,
    priceTerms: terms || null,
    nearestFreeDate: item.nextFreeDate,
    avatarUrl: item.avatarUrl ?? null,
    badges: item.badges ?? [],
  };
}

/**
 * Строка блогера из уже загруженного каталога или главной. Профиль показывает по ней шапку сразу,
 * пока полный профиль едет с сервера (ADR 0027). Нет в кэше — undefined, профиль покажет заглушку.
 */
export function findLoadedCatalogItem(queryClient: QueryClient, profileId: string): CatalogItem | undefined {
  for (const [, page] of queryClient.getQueriesData<CatalogPage>({ queryKey: catalogKeys.searches })) {
    const item = page?.items.find((row) => row.profileId === profileId);
    if (item) return item;
  }
  return undefined;
}
