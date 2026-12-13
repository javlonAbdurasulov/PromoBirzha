import { useSyncExternalStore } from 'react';
import { getAccessToken, refreshSession } from '@/shared/auth';
import { env } from '@/shared/config/env';

/**
 * Живые обновления заказов и уведомлений: одно соединение SignalR на вкладку (`/hubs/orders`).
 * Хаб только оповещает — данные по-прежнему читаются через REST, поэтому если соединения нет,
 * экраны работают как раньше, а переписка подтягивается опросом (см. usePollWhileOffline).
 */

/** То, что нужно от соединения. HubConnection из @microsoft/signalr подходит как есть; в тестах — подделка. */
export interface HubLike {
  start(): Promise<void>;
  stop(): Promise<void>;
  invoke<T = unknown>(method: string, ...args: unknown[]): Promise<T>;
  on(event: string, handler: (arg: never) => void): void;
  onreconnecting(callback: () => void): void;
  onreconnected(callback: () => void): void;
  onclose(callback: () => void): void;
}

export type HubStatus = 'off' | 'connecting' | 'live';

export interface HubEvents {
  messageAdded: (message: import('@/shared/api/types').OrderMessage) => void;
  orderChanged: (orderId: string) => void;
  /** Новое уведомление этому пользователю — для колокольчика. */
  notificationAdded: (notification: import('@/shared/api/types').AppNotification) => void;
}

const HUB_PATH = '/hubs/orders';
/** Паузы между попытками подключиться заново, если сервер недоступен: потом — раз в минуту. */
const RETRY_MS = [0, 2_000, 5_000, 10_000, 30_000, 60_000];

/**
 * Библиотека SignalR (~50 КБ) грузится отдельным файлом и только когда человек вошёл (ADR 0028):
 * гостю на главной и в каталоге она не нужна.
 */
async function signalR(): Promise<HubLike> {
  const { HubConnectionBuilder, LogLevel } = await import('@microsoft/signalr');
  return new HubConnectionBuilder()
    .withUrl(HUB_PATH, {
      // Первая попытка — с текущим токеном; если не пустили, токен мог истечь — обновляем его перед повтором.
      accessTokenFactory: async () => {
        if (attempt > 0) await refreshSession();
        return getAccessToken() ?? '';
      },
    })
    .withAutomaticReconnect(RETRY_MS.slice(1))
    .configureLogging(LogLevel.None)
    .build();
}

// В режиме заглушек бэкенда нет — подключаться некуда, работаем опросом.
let factory: (() => HubLike | Promise<HubLike>) | null = env.useMocks ? null : signalR;
let hub: HubLike | null = null;
let status: HubStatus = 'off';
let wanted = false;
let attempt = 0;
let retryTimer: ReturnType<typeof setTimeout> | null = null;
const watched = new Map<string, number>();
const statusListeners = new Set<() => void>();
const handlers: { [K in keyof HubEvents]: Set<HubEvents[K]> } = {
  messageAdded: new Set(),
  orderChanged: new Set(),
  notificationAdded: new Set(),
};

function setStatus(next: HubStatus) {
  if (status === next) return;
  status = next;
  statusListeners.forEach((listener) => listener());
}

function rewatchAll() {
  for (const orderId of watched.keys()) void hub?.invoke('Watch', orderId).catch(() => undefined);
}

function scheduleRetry() {
  if (!wanted || retryTimer) return;
  const delay = RETRY_MS[Math.min(attempt, RETRY_MS.length - 1)] ?? 60_000;
  attempt += 1;
  retryTimer = setTimeout(() => {
    retryTimer = null;
    void open();
  }, delay);
}

async function open() {
  if (!wanted || !factory) return;
  if (!hub) {
    let connection: HubLike;
    try {
      connection = await factory();
    } catch {
      // Файл библиотеки не скачался (нет сети) — попробуем позже, экраны работают опросом.
      setStatus('off');
      scheduleRetry();
      return;
    }
    // Пока библиотека грузилась, человек мог выйти.
    if (!wanted) return;
    connection.on('messageAdded', (message: never) => handlers.messageAdded.forEach((handle) => handle(message)));
    connection.on('orderChanged', (orderId: never) => handlers.orderChanged.forEach((handle) => handle(orderId)));
    connection.on('notificationAdded', (notification: never) => handlers.notificationAdded.forEach((handle) => handle(notification)));
    connection.onreconnecting(() => setStatus('connecting'));
    connection.onreconnected(() => {
      setStatus('live');
      rewatchAll();
    });
    connection.onclose(() => {
      setStatus('off');
      hub = null;
      scheduleRetry();
    });
    hub = connection;
  }
  setStatus('connecting');
  try {
    await hub.start();
    attempt = 0;
    setStatus('live');
    rewatchAll();
  } catch {
    hub = null;
    setStatus('off');
    scheduleRetry();
  }
}

/** Вошли — подключаемся; вышли — отключаемся. Вызывать при смене сессии. */
export function connectOrderHub(): void {
  if (wanted) return;
  wanted = true;
  attempt = 0;
  void open();
}

export function disconnectOrderHub(): void {
  wanted = false;
  if (retryTimer) clearTimeout(retryTimer);
  retryTimer = null;
  const current = hub;
  hub = null;
  setStatus('off');
  void current?.stop().catch(() => undefined);
}

/** Подписаться на события хаба. Возвращает отписку. */
export function onHub<K extends keyof HubEvents>(event: K, handler: HubEvents[K]): () => void {
  handlers[event].add(handler);
  return () => {
    handlers[event].delete(handler);
  };
}

/** Получать сообщения конкретного заказа, пока он открыт на экране. */
export function watchOrder(orderId: string): () => void {
  const count = watched.get(orderId) ?? 0;
  watched.set(orderId, count + 1);
  if (count === 0 && status === 'live') void hub?.invoke('Watch', orderId).catch(() => undefined);
  return () => {
    const left = (watched.get(orderId) ?? 1) - 1;
    if (left > 0) {
      watched.set(orderId, left);
      return;
    }
    watched.delete(orderId);
    if (status === 'live') void hub?.invoke('Unwatch', orderId).catch(() => undefined);
  };
}

export function useHubStatus(): HubStatus {
  return useSyncExternalStore(
    (listener) => {
      statusListeners.add(listener);
      return () => statusListeners.delete(listener);
    },
    () => status,
  );
}

/** Для тестов и режима заглушек: своё соединение вместо SignalR (null — без живых обновлений). */
export function configureOrderHub(next: (() => HubLike) | null): void {
  disconnectOrderHub();
  watched.clear();
  attempt = 0;
  factory = next;
}
