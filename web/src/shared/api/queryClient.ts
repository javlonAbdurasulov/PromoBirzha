import { QueryClient } from '@tanstack/react-query';
import { ApiError } from './problem';

/** Общий кэш запросов. При выходе очищается целиком (см. shared/auth/lifecycle.ts). */
export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      // 4xx повторять бессмысленно: ответ не изменится.
      retry: (failureCount, error) =>
        failureCount < 2 && !(error instanceof ApiError && error.status !== undefined && error.status < 500),
      refetchOnWindowFocus: false,
    },
  },
});
