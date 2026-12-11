import { MutationCache, QueryClient } from '@tanstack/react-query';
import { ApiError, shouldRefreshAfter } from './problem';

/**
 * Общий кэш запросов. При выходе очищается целиком (см. shared/auth/lifecycle.ts).
 *
 * Обрыв связи:
 * - чтение без интернета ставится на паузу и само продолжится, когда связь вернётся;
 * - действие без интернета не ждёт молча, а сразу показывает ошибку: человек сам решит, повторять ли;
 * - если действие оборвалось без ответа (могло выполниться) или его опередили (409) — перечитываем всё на экране,
 *   чтобы человек увидел настоящее состояние, а не нажал второй раз по устаревшему.
 */
export const queryClient: QueryClient = new QueryClient({
  mutationCache: new MutationCache({
    onError: (error) => {
      if (shouldRefreshAfter(error)) void queryClient.invalidateQueries();
    },
  }),
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      // 4xx повторять бессмысленно: ответ не изменится.
      retry: (failureCount, error) =>
        failureCount < 2 && !(error instanceof ApiError && error.status !== undefined && error.status < 500),
      refetchOnWindowFocus: false,
    },
    mutations: {
      networkMode: 'always',
      retry: false,
    },
  },
});
