import type { AccountRole, Order, OrderState } from '@/shared/api/types';
import type { Money } from '@/shared/money/formatMoney';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';

export const STATUS_LABEL: Record<OrderState, string> = {
  awaitingBlogger: 'Ждёт ответа блогера',
  accepted: 'Принят, ждём пост',
  published: 'Пост вышел, нужна проверка',
  completed: 'Выполнен',
  declined: 'Блогер отказался',
  cancelled: 'Отменён',
  expired: 'Блогер не ответил',
  disputed: 'Спор: ждём решения модератора',
  refunded: 'Деньги возвращены по спору',
};

/** Цвет статуса: ждём кого-то, в работе, готово, закрыто без сделки. */
export const STATUS_TONE: Record<OrderState, 'waiting' | 'active' | 'done' | 'closed'> = {
  awaitingBlogger: 'waiting',
  accepted: 'active',
  published: 'waiting',
  completed: 'done',
  declined: 'closed',
  cancelled: 'closed',
  expired: 'closed',
  disputed: 'waiting',
  refunded: 'closed',
};

export const isOpen = (status: OrderState) => status === 'awaitingBlogger' || status === 'accepted' || status === 'published' || status === 'disputed';

/** Заказ ждёт действия именно этого участника. */
export function needsMyAction(order: Order, role: AccountRole): boolean {
  if (role === 'blogger') return order.status === 'awaitingBlogger' || order.status === 'accepted';
  if (role === 'company') return order.status === 'published';
  return false;
}

const moment = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });

export const formatMoment = (iso: string) => moment.format(new Date(iso));

/**
 * Сколько по заказу идёт через сайт: столько заморожено, возвращается и выплачивается.
 * Если блогер берёт часть наличными (ADR 0021), это меньше полной цены. Старые ответы без поля — вся цена.
 */
export const onlinePart = (order: Order): Money => order.onlinePart ?? order.price;
