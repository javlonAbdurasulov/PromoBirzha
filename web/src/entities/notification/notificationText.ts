import type { NotificationKind } from '@/shared/api/types';

/** Категории — как их видит человек в настройках и в списке. */
export const KIND_TITLE: Record<NotificationKind, string> = {
  orders: 'Заказы',
  messages: 'Сообщения',
  money: 'Деньги',
  profile: 'Профиль и отзывы',
};

export const KIND_HINT: Record<NotificationKind, string> = {
  orders: 'Новый заказ, ответ блогера, публикация поста, спор и его решение',
  messages: 'Новое сообщение в переписке заказа — одно, пока вы его не прочитали',
  money: 'Оплата за выполненный заказ, выплата отправлена или отклонена',
  profile: 'Решение модератора по площадке и статистике, новый отзыв о сделке',
};

export const KINDS: readonly NotificationKind[] = ['orders', 'messages', 'money', 'profile'];

/** Действия сотрудников из журнала — по-человечески. Неизвестное действие показываем как есть. */
export const AUDIT_ACTION_TITLE: Record<string, string> = {
  'payout.paid': 'Выплата отмечена переведённой',
  'payout.rejected': 'Выплата отклонена',
  'dispute.resolved': 'Спор решён',
  'ownership.approved': 'Владение площадкой подтверждено',
  'ownership.rejected': 'Владение площадкой отклонено',
  'order.staff_message': 'Сообщение модератора в переписке',
  'stats.approved': 'Статистика подтверждена по скриншотам',
  'stats.rejected': 'Статистика по скриншотам отклонена',
  'topup.refunded': 'Оплата пополнения возвращена',
  'payments.discrepancy': 'Сверка платежей нашла расхождения',
  'account.deleted': 'Владелец удалил аккаунт',
};

export const AUDIT_TARGET_TITLE: Record<string, string> = {
  payout: 'Выплата',
  order: 'Заказ',
  channel: 'Площадка',
  top_up: 'Пополнение',
  reconciliation: 'Сверка платежей',
  user: 'Аккаунт',
};

export const ROLE_TITLE_SHORT: Record<string, string> = {
  admin: 'админ',
  moderator: 'модератор',
  system: 'система',
};

const time = new Intl.DateTimeFormat('ru-RU', { hour: '2-digit', minute: '2-digit' });
const dayMonth = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long' });
const dayMonthYear = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric' });

const sameDay = (a: Date, b: Date) =>
  a.getFullYear() === b.getFullYear() && a.getMonth() === b.getMonth() && a.getDate() === b.getDate();

/**
 * Когда пришло уведомление: «только что», «12 мин назад», «сегодня в 14:30», «вчера в 09:05»,
 * «4 декабря в 18:00», прошлый год — с годом.
 */
export function formatWhen(iso: string, now: Date = new Date()): string {
  const date = new Date(iso);
  const minutes = Math.floor((now.getTime() - date.getTime()) / 60_000);
  if (minutes < 1) return 'только что';
  if (minutes < 60) return `${minutes} мин назад`;
  if (sameDay(date, now)) return `сегодня в ${time.format(date)}`;
  const yesterday = new Date(now.getFullYear(), now.getMonth(), now.getDate() - 1);
  if (sameDay(date, yesterday)) return `вчера в ${time.format(date)}`;
  const day = date.getFullYear() === now.getFullYear() ? dayMonth.format(date) : dayMonthYear.format(date);
  return `${day} в ${time.format(date)}`;
}

/** Ссылка из уведомления — путь внутри приложения без домена («orders/…», «wallet»). Чужие адреса не открываем. */
export function notificationHref(link: string): string {
  const path = link.replace(/^\/+/, '');
  return /^[a-z0-9][a-z0-9/_-]*$/i.test(path) ? `/${path}` : '/notifications';
}
