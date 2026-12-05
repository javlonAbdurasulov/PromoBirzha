import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { toNumber } from '@/shared/api/required';
import { useHubStatus } from '@/shared/realtime/orderHub';
import { markReadInCache } from './notificationLive';
import { notificationKeys, notificationsApi } from './notificationsApi';

/**
 * Уведомления пользователя: один кэш на колокольчик и страницу.
 * Пока хаб на связи, новые приходят событием; без него — опрос раз в минуту.
 */
export function useNotifications() {
  const hub = useHubStatus();
  const query = useInfiniteQuery({
    queryKey: notificationKeys.list,
    queryFn: ({ pageParam }) => notificationsApi.list(pageParam),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => (last.hasMore ? (last.items.at(-1)?.id ?? null) : null),
    staleTime: 30_000,
    refetchInterval: hub === 'live' ? false : 60_000,
  });

  const items = query.data?.pages.flatMap((page) => page.items) ?? [];
  const unread = toNumber(query.data?.pages[0]?.unread) ?? 0;
  return { query, items, unread };
}

/** Отметить прочитанными: ids — эти, null — все. Счётчик меняется сразу; ошибка — перечитываем с сервера. */
export function useMarkRead() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (ids: string[] | null) => notificationsApi.markRead(ids),
    onMutate: (ids) => markReadInCache(queryClient, ids),
    onError: () => void queryClient.invalidateQueries({ queryKey: notificationKeys.list }),
  });
}
