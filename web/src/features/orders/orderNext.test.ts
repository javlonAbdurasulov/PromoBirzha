import type { Order } from '@/shared/api/types';
import { formatDayFromToday, formatDue, nextStep, timeLeft } from './orderNext';

// Пятница, 18 декабря 2026, 14:00 по Ташкенту.
const now = new Date('2026-12-18T09:00:00Z');

const order = (overrides: Partial<Order>): Order =>
  ({
    id: 'o1',
    status: 'awaitingBlogger',
    publishOn: '2026-12-22',
    respondBy: '2026-12-21T19:00:00Z',
    payBy: null,
    autoCompleteAt: null,
    closedAt: null,
    createdAt: '2026-12-17T09:00:00Z',
    unreadMessages: 0,
    canReview: false,
    ...overrides,
  }) as Order;

describe('что дальше по заказу', () => {
  it('срок в полночь — «до конца» предыдущего дня, иначе день и время', () => {
    expect(formatDue('2026-12-21T19:00:00Z', now)).toBe('до конца 21 декабря');
    expect(formatDue('2026-12-18T19:00:00Z', now)).toBe('до конца сегодняшнего дня');
    expect(formatDue('2026-12-18T13:30:00Z', now)).toBe('сегодня до 18:30');
    expect(formatDue('2026-12-20T05:00:00Z', now)).toBe('до 20 декабря, 10:00');
  });

  it('«осталось» — только когда меньше суток', () => {
    expect(timeLeft('2026-12-18T14:00:00Z', now)).toBe('осталось 5 ч');
    expect(timeLeft('2026-12-18T09:40:00Z', now)).toBe('осталось 40 мин');
    expect(timeLeft('2026-12-20T09:00:00Z', now)).toBeNull();
    expect(timeLeft('2026-12-18T08:00:00Z', now)).toBe('срок вышел');
  });

  it('день выхода словами от сегодняшнего', () => {
    expect(formatDayFromToday('2026-12-18', now)).toBe('сегодня');
    expect(formatDayFromToday('2026-12-19', now)).toBe('завтра');
    expect(formatDayFromToday('2026-12-23', now)).toBe('в среду, 23 декабря');
    expect(formatDayFromToday('2026-12-22', now)).toBe('во вторник, 22 декабря');
  });

  it('заявка: блогеру — ваш ход, заказчику — ждём; меньше суток — срочно', () => {
    expect(nextStep(order({}), 'blogger', now)).toMatchObject({ turn: 'mine', label: 'Ответьте на заявку', urgent: false });
    expect(nextStep(order({}), 'company', now)).toMatchObject({ turn: 'theirs', label: 'Ждём ответа блогера', when: 'до конца 21 декабря' });
    const soon = order({ publishOn: '2026-12-19', respondBy: '2026-12-18T19:00:00Z' });
    expect(nextStep(soon, 'blogger', now)).toMatchObject({ urgent: true, when: 'до конца сегодняшнего дня · осталось 10 ч' });
  });

  it('принят: до дня выхода — запланирован, в день выхода блогеру срочно, после — заказчик может отменить', () => {
    const later = order({ status: 'accepted', publishOn: '2026-12-22' });
    expect(nextStep(later, 'blogger', now)).toMatchObject({ turn: 'planned', when: 'выложить во вторник, 22 декабря' });
    expect(nextStep(later, 'company', now)).toMatchObject({ turn: 'planned', label: 'Пост запланирован' });
    const today = order({ status: 'accepted', publishOn: '2026-12-18' });
    expect(nextStep(today, 'blogger', now)).toMatchObject({ turn: 'mine', urgent: true, label: 'Сегодня выложите пост' });
    expect(nextStep(today, 'company', now)).toMatchObject({ turn: 'planned', when: 'выйдет сегодня' });
    const missed = order({ status: 'accepted', publishOn: '2026-12-16' });
    expect(nextStep(missed, 'company', now)).toMatchObject({ turn: 'mine', label: 'Пост не вышел' });
  });

  it('пост вышел: заказчику — проверить до срока, блогеру — ждать', () => {
    const published = order({ status: 'published', autoCompleteAt: '2026-12-19T09:00:00Z' });
    expect(nextStep(published, 'company', now)).toMatchObject({
      turn: 'mine',
      label: 'Проверьте пост',
      when: 'до 19 декабря, 14:00, потом засчитается сам',
    });
    expect(nextStep(published, 'blogger', now)).toMatchObject({ turn: 'theirs', label: 'Заказчик проверяет пост' });
  });

  it('закрытые — коротко; после выполненного напоминаем про отзыв', () => {
    expect(nextStep(order({ status: 'completed', canReview: true }), 'company', now)).toMatchObject({
      turn: 'closed',
      label: 'Выполнен',
      when: 'можно оставить отзыв',
    });
    expect(nextStep(order({ status: 'expired' }), 'blogger', now)).toMatchObject({ turn: 'closed', label: 'Время вышло' });
  });
});
