import type { Order } from '@/shared/api/types';

/** Кто смотрит переписку: сторона заказа или модератор. */
export type ChatViewer = 'company' | 'blogger' | 'staff';

/** Столько дней после закрытия заказа стороны ещё могут написать друг другу (как на сервере). */
export const CHAT_DAYS_AFTER_CLOSE = 30;

/** Почему писать сейчас нельзя, или null — можно. Те же правила, что на сервере; сервер всё равно проверит. */
export function chatClosedReason(order: Order, viewer: ChatViewer, now: number = Date.now()): string | null {
  if (viewer === 'staff') {
    return order.status === 'disputed' ? null : 'Модератор пишет в переписку только во время спора.';
  }
  if (!order.closedAt) return null;
  const until = new Date(order.closedAt).getTime() + CHAT_DAYS_AFTER_CLOSE * 86_400_000;
  return now > until ? `Заказ закрыт больше ${CHAT_DAYS_AFTER_CLOSE} дней назад, переписка только для чтения.` : null;
}
