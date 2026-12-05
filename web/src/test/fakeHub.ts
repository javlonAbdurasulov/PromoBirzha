import type { HubEvents, HubLike } from '@/shared/realtime/orderHub';

/** Соединение-подделка вместо SignalR: тест сам решает, когда прийти событию. */
export class FakeHub implements HubLike {
  readonly watched = new Set<string>();
  private readonly handlers = new Map<string, ((arg: never) => void)[]>();
  private closeCallback: (() => void) | null = null;

  start(): Promise<void> {
    return Promise.resolve();
  }

  stop(): Promise<void> {
    return Promise.resolve();
  }

  invoke<T = unknown>(method: string, ...args: unknown[]): Promise<T> {
    const orderId = String(args[0]);
    if (method === 'Watch') this.watched.add(orderId);
    if (method === 'Unwatch') this.watched.delete(orderId);
    return Promise.resolve(true as T);
  }

  on(event: string, handler: (arg: never) => void): void {
    this.handlers.set(event, [...(this.handlers.get(event) ?? []), handler]);
  }

  onreconnecting(): void {}

  onreconnected(): void {}

  onclose(callback: () => void): void {
    this.closeCallback = callback;
  }

  /** Сервер прислал событие. */
  emit<K extends keyof HubEvents>(event: K, arg: Parameters<HubEvents[K]>[0]): void {
    this.handlers.get(event)?.forEach((handle) => handle(arg as never));
  }

  /** Соединение оборвалось. */
  drop(): void {
    this.closeCallback?.();
  }
}

let current: FakeHub | null = null;

export const fakeHubFactory = (): HubLike => {
  current = new FakeHub();
  return current;
};

/** Последнее созданное соединение — то, к которому подключилось приложение. */
export function fakeHub(): FakeHub {
  if (!current) throw new Error('Приложение ещё не подключилось к хабу.');
  return current;
}

export function resetFakeHub(): void {
  current = null;
}
