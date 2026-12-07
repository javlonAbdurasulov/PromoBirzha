import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';
import { caller, json, problem, unauthorized } from './auth';

/**
 * Заглушки уведомлений, настроек каналов, Telegram и журнала действий. Состояние в памяти;
 * resetNotificationMocks() — между тестами, mockNotification() — добавить уведомление в тесте.
 * Telegram: после выдачи ссылки следующий запрос статуса считает, что человек нажал «Start».
 */
type S = components['schemas'];

const BOT = 'promobirzha_bot';
const PAGE = 30;
const DEFAULT_SETTINGS: S['NotificationSettingsDto'] = {
  emailOrders: true,
  emailMessages: false,
  emailMoney: true,
  telegramOrders: true,
  telegramMessages: true,
  telegramMoney: true,
  emailProfile: true,
  telegramProfile: true,
};

let notifications = new Map<string, S['NotificationResponse'][]>();
let settings = new Map<string, S['NotificationSettingsDto']>();
let telegram = new Map<string, { linkIssued: boolean; linked: S['TelegramStatusResponse'] | null }>();
let audit: S['AuditEntryResponse'][] = [];
let telegramAvailable = true;
let counter = 0;

const newId = () => `0190f7a4-7777-7000-8000-${String(++counter).padStart(12, '0')}`;

export function resetNotificationMocks(): void {
  notifications = new Map();
  settings = new Map();
  telegram = new Map();
  audit = [];
  telegramAvailable = true;
  counter = 0;
}

/** Для тестов: уведомление пользователю. Новые — сверху. */
export function mockNotification(userId: string, patch: Partial<S['NotificationResponse']> = {}): S['NotificationResponse'] {
  const notification: S['NotificationResponse'] = {
    id: newId(),
    kind: 'orders',
    title: 'Новый заказ от Kofe Lab',
    text: 'Пост в Telegram за 1 200 000 сум на 8 декабря. Ответьте до 6 декабря.',
    link: 'orders/0190f7a4-5555-7000-8000-000000000001',
    createdAt: new Date().toISOString(),
    read: false,
    ...patch,
  };
  notifications.set(userId, [notification, ...(notifications.get(userId) ?? [])]);
  return notification;
}

/** Для тестов: запись журнала действий. */
export function mockAuditEntry(patch: Partial<S['AuditEntryResponse']> = {}): S['AuditEntryResponse'] {
  const entry: S['AuditEntryResponse'] = {
    id: newId(),
    createdAt: new Date().toISOString(),
    actorUserId: '0190f7a4-0000-7000-8000-000000000003',
    actorEmail: 'admin@example.com',
    actorRole: 'admin',
    action: 'payout.paid',
    targetType: 'payout',
    targetId: '0190f7a4-5555-7000-8000-000000000042',
    details: '600 000 сум на Счёт •••• 4821, Kapitalbank, поручение ПП-1042',
    ipAddress: '203.0.113.7',
    ...patch,
  };
  audit = [entry, ...audit];
  return entry;
}

/** Для тестов: бот не настроен на сервере. */
export function mockTelegramUnavailable(): void {
  telegramAvailable = false;
}

/** Для режима заглушек: несколько уведомлений, чтобы колокольчик было на чём посмотреть. */
export function seedDemoNotifications(): void {
  const minutesAgo = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString();
  for (const userId of ['0190f7a4-0000-7000-8000-000000000001', '0190f7a4-0000-7000-8000-000000000002']) {
    mockNotification(userId, { kind: 'money', title: 'Деньги за заказ на балансе', text: '1 080 000 сум за пост в @dilnoza_eats.', link: 'wallet', createdAt: minutesAgo(60 * 26), read: true });
    mockNotification(userId, { kind: 'messages', title: 'Новое сообщение от Kofe Lab', text: 'Логотип пришлём завтра утром, текст поста — во вложении.', createdAt: minutesAgo(42) });
    mockNotification(userId, { createdAt: minutesAgo(3) });
  }
}

const list = (userId: string) => notifications.get(userId) ?? [];
const statusOf = (userId: string): S['TelegramStatusResponse'] => {
  const state = telegram.get(userId);
  if (!telegramAvailable) return { available: false, botUsername: null, linked: false, username: null, linkedAt: null };
  if (state?.linkIssued && !state.linked) {
    state.linked = { available: true, botUsername: BOT, linked: true, username: 'dilnoza_k', linkedAt: new Date().toISOString() };
    state.linkIssued = false;
  }
  return state?.linked ?? { available: true, botUsername: BOT, linked: false, username: null, linkedAt: null };
};

export const notificationHandlers = [
  http.get('/api/notifications', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const all = list(who.user.me.id);
    const before = new URL(request.url).searchParams.get('before');
    const start = before ? all.findIndex((n) => n.id === before) + 1 : 0;
    const slice = all.slice(start, start + PAGE);
    return HttpResponse.json({ items: slice, hasMore: start + PAGE < all.length, unread: all.filter((n) => !n.read).length });
  }),

  http.post('/api/notifications/read', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const ids = (await json(request))['ids'] as string[] | null;
    notifications.set(
      who.user.me.id,
      list(who.user.me.id).map((n) => (ids === null || ids.length === 0 || ids.includes(n.id) ? { ...n, read: true } : n)),
    );
    return new HttpResponse(null, { status: 204 });
  }),

  http.get('/api/notifications/settings', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    return HttpResponse.json(settings.get(who.user.me.id) ?? DEFAULT_SETTINGS);
  }),

  http.put('/api/notifications/settings', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const body = (await json(request)) as unknown as S['NotificationSettingsDto'];
    settings.set(who.user.me.id, body);
    return HttpResponse.json(body);
  }),

  http.get('/api/notifications/telegram', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    return HttpResponse.json(statusOf(who.user.me.id));
  }),

  http.post('/api/notifications/telegram/link', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    if (!telegramAvailable) return problem(409, 'telegram.unavailable', 'Уведомления в Telegram пока недоступны.');
    telegram.set(who.user.me.id, { linkIssued: true, linked: null });
    return HttpResponse.json({
      url: `https://t.me/${BOT}?start=mock-code-${counter}`,
      expiresAt: new Date(Date.now() + 10 * 60_000).toISOString(),
    });
  }),

  http.delete('/api/notifications/telegram', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    telegram.delete(who.user.me.id);
    return new HttpResponse(null, { status: 204 });
  }),

  http.get('/api/admin/audit', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    if (who.user.me.role !== 'admin' || who.amr !== 'mfa') return new HttpResponse(null, { status: 403 });
    const query = new URL(request.url).searchParams;
    const action = query.get('action');
    const items = audit.filter((entry) => !action || entry.action === action);
    return HttpResponse.json({ items: items.slice(0, 50), hasMore: items.length > 50 });
  }),
];
