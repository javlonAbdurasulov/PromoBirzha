import { api } from '@/shared/api/client';
import { required } from '@/shared/api/required';
import type { BloggerInsights, HomeStats } from '@/shared/api/types';

export const statsKeys = {
  home: ['stats', 'home'] as const,
  insights: ['stats', 'insights'] as const,
};

/** Подборки главной пересчитываются раз в час — чаще спрашивать незачем. */
export const HOME_STATS_STALE_MS = 10 * 60_000;

export const statsApi = {
  home: async (signal?: AbortSignal): Promise<HomeStats> =>
    required((await api.GET('/api/stats/home', { signal: signal ?? null })).data),

  insights: async (signal?: AbortSignal): Promise<BloggerInsights> =>
    required((await api.GET('/api/blogger/insights', { signal: signal ?? null })).data),

  /**
   * Профиль открыли — отметка для счётчика «посетители профиля». Ответ не нужен, ошибка не важна:
   * человек пришёл смотреть профиль, а не ждать счётчик.
   */
  recordView: (profileId: string): void => {
    void api.POST('/api/bloggers/{profileId}/views', { params: { path: { profileId } } }).catch(() => undefined);
  },
};
