import type { AccountRole, Order, OrderState } from '@/shared/api/types';
import { toNumber } from '@/shared/api/required';
import { parseDateOnly, PLATFORM_TIME_ZONE, tashkentDayOf, toDateOnly } from '@/shared/lib/date';
import { addonsToAnswer } from './addons';
import { isOpen } from './orderText';

/**
 * Чей сейчас ход по заказу — с точки зрения того, кто смотрит:
 * mine — нужно ваше действие; theirs — ждём другую сторону или модератора; planned — всё решено, ждём дня выхода;
 * closed — заказ закрыт.
 */
export type Turn = 'mine' | 'theirs' | 'planned' | 'closed';

export interface NextStep {
  turn: Turn;
  /** Коротко, что сейчас и кто действует: «Ответьте на заявку», «Ждём оплату заказчика». */
  label: string;
  /** Срок или подсказка: «до конца 24 декабря · осталось 5 ч», «выйдет завтра». */
  when: string | null;
  /** Ваш ход и до срока меньше суток (или срок уже прошёл). */
  urgent: boolean;
  /** Ближайший срок или день выхода, мс — для сортировки: что раньше, то выше. */
  sortAt: number;
}

const DAY_MS = 86_400_000;

const timeOfDay = new Intl.DateTimeFormat('ru-RU', { hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });
const dayMonth = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', timeZone: PLATFORM_TIME_ZONE });
const weekdayLong = new Intl.DateTimeFormat('ru-RU', { weekday: 'long' });
const dayMonthLong = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long' });

/** После «в» нужен винительный падеж: «в среду», «в пятницу»; перед «вторником» — «во». */
const WEEKDAY_ACCUSATIVE: Record<string, string> = { среда: 'среду', пятница: 'пятницу', суббота: 'субботу' };

/**
 * Срок словами, по Ташкенту. Сроки на платформе обычно кончаются в полночь — тогда «до конца 21 декабря»,
 * а не «до 22 декабря, 00:00», которое читают как «ещё весь день 22-го».
 */
export function formatDue(iso: string, now: Date): string {
  const due = new Date(iso);
  const today = tashkentDayOf(now);
  if (timeOfDay.format(due) === '00:00') {
    const lastDay = new Date(due.getTime() - 60_000);
    return tashkentDayOf(lastDay) === today ? 'до конца сегодняшнего дня' : `до конца ${dayMonth.format(lastDay)}`;
  }
  return tashkentDayOf(due) === today ? `сегодня до ${timeOfDay.format(due)}` : `до ${dayMonth.format(due)}, ${timeOfDay.format(due)}`;
}

/** «осталось 5 ч», «осталось 40 мин» — только когда до срока меньше суток; «срок вышел», если уже прошёл. */
export function timeLeft(iso: string, now: Date): string | null {
  const left = new Date(iso).getTime() - now.getTime();
  if (left <= 0) return 'срок вышел';
  if (left >= DAY_MS) return null;
  const minutes = Math.ceil(left / 60_000);
  return minutes < 60 ? `осталось ${minutes} мин` : `осталось ${Math.floor(minutes / 60)} ч`;
}

/** День выхода относительно сегодняшнего: «сегодня», «завтра», «в пятницу, 25 декабря». */
export function formatDayFromToday(day: string, now: Date): string {
  const today = tashkentDayOf(now);
  if (day === today) return 'сегодня';
  const tomorrow = parseDateOnly(today);
  tomorrow.setDate(tomorrow.getDate() + 1);
  if (day === toDateOnly(tomorrow)) return 'завтра';
  const date = parseDateOnly(day);
  const weekday = weekdayLong.format(date);
  return `${weekday === 'вторник' ? 'во' : 'в'} ${WEEKDAY_ACCUSATIVE[weekday] ?? weekday}, ${dayMonthLong.format(date)}`;
}

const CLOSED_LABEL: Partial<Record<OrderState, string>> = {
  completed: 'Выполнен',
  declined: 'Отклонена',
  cancelled: 'Отменён',
  expired: 'Время вышло',
  refunded: 'Деньги возвращены',
};

const dayStart = (day: string) => parseDateOnly(day).getTime();

/** Ход по сроку: «до конца 24 декабря», а если меньше суток — ещё и «осталось 5 ч». */
function byDue(turn: Turn, label: string, iso: string | null | undefined, now: Date, tail?: string): NextStep {
  if (!iso) return { turn, label, when: tail ?? null, urgent: false, sortAt: Number.POSITIVE_INFINITY };
  const left = timeLeft(iso, now);
  const due = formatDue(iso, now) + (tail ? `, ${tail}` : '');
  return {
    turn,
    label,
    when: left ? `${due} · ${left}` : due,
    urgent: turn === 'mine' && left !== null,
    sortAt: new Date(iso).getTime(),
  };
}

/**
 * Что дальше по заказу для того, кто смотрит (`side` — из `sideOf`): чей ход, что сделать и до когда.
 * Одна таблица для списка заказов, шапки заказа и счётчика в шапке сайта — чтобы везде было одинаково.
 */
export function nextStep(order: Order, side: AccountRole, now: Date): NextStep {
  const step = orderStep(order, side, now);
  // Доп другой стороны (ADR 0044) ждёт ответа — это ваш ход, если нет дела важнее.
  return step.turn === 'planned' && addonsToAnswer(order, side).length > 0 ? { ...step, turn: 'mine', label: 'Ответьте на доп' } : step;
}

function orderStep(order: Order, side: AccountRole, now: Date): NextStep {
  const today = tashkentDayOf(now);
  const publish = dayStart(order.publishOn);

  if (!isOpen(order.status)) {
    const review = order.status === 'completed' && order.canReview ? 'можно оставить отзыв' : null;
    return {
      turn: 'closed',
      label: CLOSED_LABEL[order.status] ?? order.status,
      when: review,
      urgent: false,
      sortAt: order.closedAt ? new Date(order.closedAt).getTime() : new Date(order.createdAt).getTime(),
    };
  }

  if (side === 'blogger') {
    switch (order.status) {
      case 'awaitingBlogger':
        return byDue('mine', 'Ответьте на заявку', order.respondBy, now);
      case 'awaitingPayment':
        return byDue('theirs', 'Ждём оплату заказчика', order.payBy, now);
      case 'accepted':
        if (order.publishOn > today) {
          return { turn: 'planned', label: 'Пост запланирован', when: `выложить ${formatDayFromToday(order.publishOn, now)}`, urgent: false, sortAt: publish };
        }
        return order.publishOn === today
          ? { turn: 'mine', label: 'Сегодня выложите пост', when: 'и пришлите сюда ссылку на него', urgent: true, sortAt: publish }
          : { turn: 'mine', label: 'Пришлите ссылку на пост', when: 'день выхода прошёл', urgent: true, sortAt: publish };
      case 'published':
        return byDue('theirs', 'Заказчик проверяет пост', order.autoCompleteAt, now, 'потом оплата придёт сама');
      default:
        return { turn: 'mine', label: 'Спор: ответьте модератору', when: 'в переписке заказа', urgent: false, sortAt: publish };
    }
  }

  switch (order.status) {
    case 'awaitingBlogger':
      return byDue('theirs', 'Ждём ответа блогера', order.respondBy, now);
    case 'awaitingPayment':
      return byDue('mine', 'Оплатите заказ', order.payBy, now);
    case 'accepted':
      return order.publishOn >= today
        ? { turn: 'planned', label: 'Пост запланирован', when: `выйдет ${formatDayFromToday(order.publishOn, now)}`, urgent: false, sortAt: publish }
        : { turn: 'mine', label: 'Пост не вышел', when: 'можно отменить заказ — деньги вернутся', urgent: false, sortAt: publish };
    case 'published':
      return byDue('mine', 'Проверьте пост', order.autoCompleteAt, now, 'потом засчитается сам');
    default:
      return { turn: 'theirs', label: 'Спор у модератора', when: 'деньги заморожены до решения', urgent: false, sortAt: publish };
  }
}

/** Заказ надо открыть: ваш ход или новые сообщения в открытом заказе. */
export const needsAttention = (order: Order, step: NextStep) =>
  step.turn === 'mine' || (step.turn !== 'closed' && (toNumber(order.unreadMessages) ?? 0) > 0);
