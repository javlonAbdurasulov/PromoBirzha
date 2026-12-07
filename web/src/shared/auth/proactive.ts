import { refreshSession } from './refresh';
import { getAccessToken, getSessionVersion, subscribe } from './session';

/** За сколько до истечения обновлять токен. */
const LEAD_MS = 60_000;
/** Разброс, чтобы вкладки с одним токеном не шли за новым в одну секунду. */
const JITTER_MS = 10_000;
const MIN_DELAY_MS = 5_000;

let timer: ReturnType<typeof setTimeout> | undefined;
let scheduledFor: string | null = null;

/** Срок жизни из поля exp access-токена (JWT); null — токен не JWT или без срока. */
export function tokenExpiresAt(token: string): number | null {
  const payload = token.split('.')[1];
  if (!payload) return null;
  try {
    const json = atob(payload.replace(/-/g, '+').replace(/_/g, '/').padEnd(Math.ceil(payload.length / 4) * 4, '='));
    const exp = (JSON.parse(json) as { exp?: unknown }).exp;
    return typeof exp === 'number' ? exp * 1000 : null;
  } catch {
    return null;
  }
}

function reschedule(): void {
  const token = getAccessToken();
  if (token === scheduledFor) return;
  scheduledFor = token;
  clearTimeout(timer);
  timer = undefined;

  const expiresAt = token ? tokenExpiresAt(token) : null;
  if (expiresAt === null) return;

  const delay = Math.max(MIN_DELAY_MS, expiresAt - Date.now() - LEAD_MS - Math.random() * JITTER_MS);
  timer = setTimeout(() => {
    // Не вышло (нет сети, сессию отозвали) — не страшно: первый запрос с 401 повторит попытку и, если надо, выведет.
    void refreshSession(getSessionVersion());
  }, delay);
}

let stop: (() => void) | null = null;

/**
 * Обновлять access-токен заранее, за минуту до истечения: запросы не упираются в 401 и не ждут refresh,
 * а SignalR не рвётся из-за просроченного токена. Таймер переставляется при каждой смене токена —
 * и своей, и пришедшей из соседней вкладки.
 */
export function startProactiveRefresh(): () => void {
  stop ??= subscribe(reschedule);
  reschedule();
  return stopProactiveRefresh;
}

export function stopProactiveRefresh(): void {
  stop?.();
  stop = null;
  clearTimeout(timer);
  timer = undefined;
  scheduledFor = null;
}
