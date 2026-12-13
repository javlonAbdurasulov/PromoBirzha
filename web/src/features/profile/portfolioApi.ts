import { api } from '@/shared/api/client';
import { required } from '@/shared/api/required';
import type { components } from '@/shared/api/schema';
import type { PortfolioItem } from '@/shared/api/types';

type Schemas = components['schemas'];

export const portfolioKeys = {
  own: ['blogger', 'portfolio'] as const,
};

const item = (itemId: string) => ({ params: { path: { itemId } } });

/** Портфолио блогера (ADR 0029): до 9 работ — свои ссылки и работы из сделок на сайте. */
export const portfolioApi = {
  own: async (): Promise<PortfolioItem[]> => required((await api.GET('/api/blogger/portfolio')).data),

  add: async (body: Schemas['AddPortfolioItemRequest']): Promise<PortfolioItem> =>
    required((await api.POST('/api/blogger/portfolio', { body })).data),

  addDeal: async (body: Schemas['AddDealToPortfolioRequest']): Promise<PortfolioItem> =>
    required((await api.POST('/api/blogger/portfolio/deals', { body })).data),

  update: async (itemId: string, body: Schemas['UpdatePortfolioItemRequest']): Promise<PortfolioItem> =>
    required((await api.PUT('/api/blogger/portfolio/{itemId}', { ...item(itemId), body })).data),

  setCover: async (itemId: string, fileId: string | null): Promise<PortfolioItem> =>
    required((await api.PUT('/api/blogger/portfolio/{itemId}/cover', { ...item(itemId), body: { fileId } })).data),

  remove: async (itemId: string): Promise<void> => {
    await api.DELETE('/api/blogger/portfolio/{itemId}', item(itemId));
  },
};

/** Номер ролика YouTube из ссылки — чтобы открыть плеер прямо в профиле. null — не YouTube или не ролик. */
export function youTubeId(url: string): string | null {
  try {
    const parsed = new URL(url);
    const host = parsed.hostname.replace(/^www\.|^m\./, '');
    const id =
      host === 'youtu.be'
        ? parsed.pathname.slice(1)
        : host === 'youtube.com'
          ? (parsed.searchParams.get('v') ?? parsed.pathname.match(/^\/(?:shorts|embed|live)\/([^/]+)/)?.[1] ?? null)
          : null;
    return id && /^[\w-]{6,20}$/.test(id) ? id : null;
  } catch {
    return null;
  }
}
