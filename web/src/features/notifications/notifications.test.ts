import { QueryClient } from '@tanstack/react-query';
import { formatWhen, notificationHref } from '@/entities/notification/notificationText';
import type { AppNotification } from '@/shared/api/types';
import { markReadInCache, prependNotification, type NotificationsData } from './notificationLive';
import { notificationKeys } from './notificationsApi';

const NOW = new Date(2026, 11, 6, 15, 0);

describe('когда пришло уведомление', () => {
  it.each([
    [new Date(2026, 11, 6, 14, 59, 40), 'только что'],
    [new Date(2026, 11, 6, 14, 48), '12 мин назад'],
    [new Date(2026, 11, 6, 9, 5), 'сегодня в 09:05'],
    [new Date(2026, 11, 5, 18, 30), 'вчера в 18:30'],
    [new Date(2026, 11, 1, 8, 0), '1 декабря в 08:00'],
    [new Date(2025, 10, 3, 8, 0), '3 ноября 2025 г. в 08:00'],
  ])('%s → %s', (date, text) => {
    expect(formatWhen(date.toISOString(), NOW)).toBe(text);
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
