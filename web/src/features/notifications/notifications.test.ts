import { QueryClient } from '@tanstack/react-query';
import { formatWhen, notificationHref } from '@/entities/notification/notificationText';
import type { AppNotification } from '@/shared/api/types';
import { markReadInCache, prependNotification, type NotificationsData } from './notificationLive';
import { notificationKeys } from './notificationsApi';

// 15:00 по Ташкенту (UTC+5). Время пишем в UTC: результат не должен зависеть от часового пояса браузера.
const NOW = new Date('2026-12-06T10:00:00Z');

describe('когда пришло уведомление', () => {
  it.each([
    ['2026-12-06T09:59:40Z', 'только что'],
    ['2026-12-06T09:48:00Z', '12 мин назад'],
    ['2026-12-06T04:05:00Z', 'сегодня в 09:05'],
    ['2026-12-05T19:30:00Z', 'сегодня в 00:30'],
    ['2026-12-05T13:30:00Z', 'вчера в 18:30'],
    ['2026-12-01T03:00:00Z', '1 декабря в 08:00'],
    ['2025-11-03T03:00:00Z', '3 ноября 2025 г. в 08:00'],
  ])('%s → %s', (iso, text) => {
    expect(formatWhen(iso, NOW)).toBe(text);
  });
});

describe('ссылка из уведомления', () => {
  it('ведёт только внутрь приложения', () => {
    expect(notificationHref('orders/0190f7a4-5555-7000-8000-000000000001')).toBe('/orders/0190f7a4-5555-7000-8000-000000000001');
    expect(notificationHref('wallet')).toBe('/wallet');
    expect(notificationHref('https://evil.example/phish')).toBe('/notifications');
    expect(notificationHref('//evil.example')).toBe('/notifications');
    expect(notificationHref('javascript:alert(1)')).toBe('/notifications');
  });
});

describe('кэш колокольчика', () => {
  const item = (id: string, read = false): AppNotification => ({
    id,
    kind: 'orders',
    title: id,
    text: '',
    link: 'orders/1',
    createdAt: NOW.toISOString(),
    read,
  });

  const seed = (items: AppNotification[], unread: number) => {
    const client = new QueryClient();
    client.setQueryData<NotificationsData>(notificationKeys.list, {
      pages: [{ items, hasMore: false, unread }],
      pageParams: [null],
    });
    return client;
  };
  const first = (client: QueryClient) => client.getQueryData<NotificationsData>(notificationKeys.list)?.pages[0];

  it('новое — наверх и +1, повтор того же события ничего не меняет', () => {
    const client = seed([item('a')], 1);
    prependNotification(client, item('b'));
    prependNotification(client, item('b'));
    expect(first(client)?.items.map((n) => n.id)).toEqual(['b', 'a']);
    expect(first(client)?.unread).toBe(2);
  });

  it('прочитать одно — минус один, прочитать все — ноль', () => {
    const client = seed([item('a'), item('b'), item('c', true)], 2);
    markReadInCache(client, ['a', 'c']);
    expect(first(client)?.unread).toBe(1);
    expect(first(client)?.items.find((n) => n.id === 'a')?.read).toBe(true);
    markReadInCache(client, null);
    expect(first(client)?.unread).toBe(0);
    expect(first(client)?.items.every((n) => n.read)).toBe(true);
  });
});
