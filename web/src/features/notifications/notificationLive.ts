import type { InfiniteData, QueryClient } from '@tanstack/react-query';
import { toNumber } from '@/shared/api/required';
import type { AppNotification, NotificationsPage } from '@/shared/api/types';
import { onHub } from '@/shared/realtime/orderHub';
import { offerKeys } from '@/features/offers/offersApi';
import { pitchKeys } from '@/features/offers/pitchesApi';
import { orderKeys } from '@/features/orders/ordersApi';
import { notificationKeys } from './notificationsApi';

export type NotificationsData = InfiniteData<NotificationsPage, string | null>;

/** Новое уведомление — наверх списка и +1 к счётчику, если его там ещё нет (повтор события). */
export function prependNotification(queryClient: QueryClient, notification: AppNotification): void {
  const data = queryClient.getQueryData<NotificationsData>(notificationKeys.list);
  if (!data) {
    // Список ещё не загружали — загрузим, когда понадобится.
    void queryClient.invalidateQueries({ queryKey: notificationKeys.list });
    return;
  }

  if (data.pages.some((page) => page.items.some((item) => item.id === notification.id))) return;
  const [newest, ...older] = data.pages;
  if (!newest) return;
  const unread = (toNumber(newest.unread) ?? 0) + (notification.read ? 0 : 1);
  queryClient.setQueryData<NotificationsData>(notificationKeys.list, {
    ...data,
    pages: [{ ...newest, items: [notification, ...newest.items], unread }, ...older],
  });
}

/** Отметить прочитанными в кэше сразу, не дожидаясь сервера: ids — эти, null — все. */
export function markReadInCache(queryClient: QueryClient, ids: readonly string[] | null): void {
  queryClient.setQueryData<NotificationsData>(notificationKeys.list, (data) => {
    if (!data) return data;
    let changed = 0;
    const pages = data.pages.map((page) => ({
      ...page,
      items: page.items.map((item) => {
        if (item.read || (ids !== null && !ids.includes(item.id))) return item;
        changed += 1;
        return { ...item, read: true };
      }),
    }));
    const [newest, ...older] = pages;
    if (!newest) return data;
    const unread = ids === null ? 0 : Math.max(0, (toNumber(newest.unread) ?? 0) - changed);
    return { ...data, pages: [{ ...newest, unread }, ...older] };
  });
}

/**
 * Событие хаба → колокольчик. Уведомление о заказе — ещё и повод перечитать список заказов:
 * счётчик активных у «Заказы» в шапке обновится вместе с колокольчиком.
 */
export function bindNotificationLive(queryClient: QueryClient): () => void {
  return onHub('notificationAdded', (notification) => {
    prependNotification(queryClient, notification);
    if (notification.link.startsWith('/orders')) void queryClient.invalidateQueries({ queryKey: orderKeys.list });
    if (notification.link.startsWith('/offers')) void queryClient.invalidateQueries({ queryKey: offerKeys.all });
    if (notification.link.startsWith('/pitches')) void queryClient.invalidateQueries({ queryKey: pitchKeys.all });
  });
}
