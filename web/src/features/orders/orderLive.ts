import type { InfiniteData, QueryClient } from '@tanstack/react-query';
import { walletKeys } from '@/features/payments/paymentsApi';
import type { MessagesPage, OrderMessage } from '@/shared/api/types';
import { onHub } from '@/shared/realtime/orderHub';
import { disputeKeys, orderKeys } from './ordersApi';

export type MessagesData = InfiniteData<MessagesPage, string | null>;

/** Добавить сообщение в загруженную переписку, если его там ещё нет (повтор события или своё же сообщение). */
export function appendMessage(queryClient: QueryClient, message: OrderMessage): void {
  queryClient.setQueryData<MessagesData>(orderKeys.messages(message.orderId), (data) => {
    if (!data) return data;
    if (data.pages.some((page) => page.items.some((item) => item.id === message.id))) return data;
    const [newest, ...older] = data.pages;
    if (!newest) return data;
    return { ...data, pages: [{ ...newest, items: [...newest.items, message] }, ...older] };
  });
}

/** Заказ поменялся где-то ещё: перечитать его, список, баланс и очередь споров. */
export function refreshOrder(queryClient: QueryClient, orderId: string): Promise<unknown> {
  return Promise.all([
    queryClient.invalidateQueries({ queryKey: orderKeys.one(orderId), exact: true }),
    queryClient.invalidateQueries({ queryKey: orderKeys.report(orderId) }),
    queryClient.invalidateQueries({ queryKey: orderKeys.list }),
    queryClient.invalidateQueries({ queryKey: walletKeys.all }),
    queryClient.invalidateQueries({ queryKey: disputeKeys.all }),
  ]);
}

/** События хаба → кэш запросов. Подключается один раз на всё приложение. */
export function bindOrderLive(queryClient: QueryClient): () => void {
  const offMessage = onHub('messageAdded', (message) => appendMessage(queryClient, message));
  const offOrder = onHub('orderChanged', (orderId) => void refreshOrder(queryClient, orderId));
  return () => {
    offMessage();
    offOrder();
  };
}
