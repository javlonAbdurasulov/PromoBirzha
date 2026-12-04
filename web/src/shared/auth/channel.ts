import type { Me } from '@/shared/api/types';

/**
 * Связь между вкладками одного браузера. Вкладка, обновившая токен, сообщает новый остальным —
 * им не нужно делать свой refresh. Выход в одной вкладке завершает сессию во всех.
 * BroadcastChannel работает только внутри одного origin: чужой сайт сообщения не увидит.
 */
export type AuthMessage = { type: 'session'; accessToken: string; user: Me } | { type: 'logout' };

const CHANNEL_NAME = 'promobirzha-auth';

let channel: BroadcastChannel | null = null;

function getChannel(): BroadcastChannel | null {
  if (typeof BroadcastChannel === 'undefined') return null;
  channel ??= new BroadcastChannel(CHANNEL_NAME);
  return channel;
}

export function broadcast(message: AuthMessage): void {
  getChannel()?.postMessage(message);
}

export function listen(handler: (message: AuthMessage) => void): () => void {
  const current = getChannel();
  if (!current) return () => undefined;

  const onMessage = (event: MessageEvent<unknown>) => {
    const data = event.data;
    if (typeof data !== 'object' || data === null || !('type' in data)) return;
    if (data.type === 'logout') {
      handler({ type: 'logout' });
    } else if (data.type === 'session' && 'accessToken' in data && 'user' in data && typeof data.accessToken === 'string') {
      handler(data as AuthMessage);
    }
  };

  current.addEventListener('message', onMessage);
  return () => current.removeEventListener('message', onMessage);
}
