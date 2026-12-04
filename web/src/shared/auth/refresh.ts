import type { AuthSession } from '@/shared/api/types';
import { broadcast } from './channel';
import { CSRF_HEADER } from './csrf';
import { getAccessToken, getSessionVersion, setSession } from './session';

const LOCK_NAME = 'promobirzha-auth-refresh';

let inFlight: Promise<boolean> | null = null;

/**
 * Один refresh на все вкладки.
 * - Внутри вкладки: параллельные запросы, получившие 401, ждут один и тот же промис.
 * - Между вкладками: Web Locks пропускает к refresh только одну вкладку. Остальные, дождавшись
 *   блокировки, видят, что токен уже обновлён (пришёл через BroadcastChannel), и не шлют свой.
 * Иначе бэкенд увидит повтор старого refresh-токена и завершит сессию как украденную.
 *
 * @param seenVersion версия токена, с которой ушёл неудачный запрос.
 * @returns true — токен свежий, запрос можно повторить.
 */
export function refreshSession(seenVersion: number = getSessionVersion()): Promise<boolean> {
  inFlight ??= withLock(() => runRefresh(seenVersion)).finally(() => {
    inFlight = null;
  });
  return inFlight;
}

async function withLock(work: () => Promise<boolean>): Promise<boolean> {
  const locks = typeof navigator !== 'undefined' ? navigator.locks : undefined;
  return locks ? await locks.request(LOCK_NAME, work) : work();
}

async function runRefresh(seenVersion: number): Promise<boolean> {
  if (getSessionVersion() !== seenVersion && getAccessToken() !== null) {
    return true;
  }

  let response: Response;
  try {
    response = await fetch(new URL('/api/auth/refresh', window.location.origin), {
      method: 'POST',
      credentials: 'same-origin',
      headers: { [CSRF_HEADER]: '1', Accept: 'application/json' },
    });
  } catch {
    return false;
  }

  if (!response.ok) return false;

  const body = (await response.json()) as AuthSession;
  setSession(body.accessToken, body.user);
  broadcast({ type: 'session', accessToken: body.accessToken, user: body.user });
  return true;
}
