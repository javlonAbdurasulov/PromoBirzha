import type { AccountRole, Order, OrderState } from '@/shared/api/types';
import type { Money } from '@/shared/money/formatMoney';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';

export const STATUS_LABEL: Record<OrderState, string> = {
  awaitingBlogger: 'Заявка ждёт ответа блогера',
  awaitingPayment: 'Блогер принял, ждём оплату',
  accepted: 'Принят, ждём пост',
  published: 'Пост вышел, нужна проверка',
  completed: 'Выполнен',
  declined: 'Отклонена',
  cancelled: 'Отменён',
  expired: 'Время вышло',
  disputed: 'Спор: ждём решения модератора',
  refunded: 'Деньги возвращены по спору',
};

/** Цвет статуса: ждём кого-то, в работе, готово, закрыто без сделки. */
export const STATUS_TONE: Record<OrderState, 'waiting' | 'active' | 'done' | 'closed'> = {
  awaitingBlogger: 'waiting',
  awaitingPayment: 'waiting',
  accepted: 'active',
  published: 'waiting',
  completed: 'done',
  declined: 'closed',
  cancelled: 'closed',
  expired: 'closed',
  disputed: 'waiting',
  refunded: 'closed',
};

export const isOpen = (status: OrderState) =>
  status === 'awaitingBlogger' || status === 'awaitingPayment' || status === 'accepted' || status === 'published' || status === 'disputed';

/** Деньги по заказу сейчас заморожены на платформе: блогер принял и заказ оплачен, сделка не закрыта. */
export const isMoneyHeld = (order: Order) =>
  !order.paymentDue && (order.status === 'accepted' || order.status === 'published' || order.status === 'disputed');

/** Телефон «+998901234567» → «+998 90 123 45 67». */
export function formatPhone(phone: string): string {
  const match = /^\+998(\d{2})(\d{3})(\d{2})(\d{2})$/.exec(phone);
  return match ? `+998 ${match[1]} ${match[2]} ${match[3]} ${match[4]}` : phone;
}

/** Заказ ждёт действия именно этого участника. */
export function needsMyAction(order: Order, role: AccountRole): boolean {
  if (role === 'blogger') return order.status === 'awaitingBlogger' || order.status === 'accepted';
  if (role === 'company') return order.status === 'published' || order.status === 'awaitingPayment';
  return false;
}

const moment = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });

export const formatMoment = (iso: string) => moment.format(new Date(iso));

/**
 * Сколько по заказу идёт через сайт: столько заморожено, возвращается и выплачивается.
 * Если блогер берёт часть наличными (ADR 0021), это меньше полной цены. Старые ответы без поля — вся цена.
 */
export const onlinePart = (order: Order): Money => order.onlinePart ?? order.price;

/**
 * Кем смотрящий приходится заказу. Блогер может быть и исполнителем, и заказчиком (ADR 0023), поэтому сторона берётся
 * из ответа сервера, а роль аккаунта — только запасной вариант для старых ответов.
 */
export function sideOf(order: Order, accountRole: AccountRole): AccountRole {
  if (order.viewerSide === 'blogger') return 'blogger';
  if (order.viewerSide === 'company') return 'company';
  return accountRole;
}
