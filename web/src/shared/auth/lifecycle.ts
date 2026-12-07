import { queryClient } from '@/shared/api/queryClient';
import { broadcast, listen } from './channel';
import { CSRF_HEADER } from './csrf';
import { clearDrafts } from './drafts';
import { startProactiveRefresh, stopProactiveRefresh } from './proactive';
import { refreshSession } from './refresh';
import { getSession, setAnonymous, setSession } from './session';

/** Всё, что знает о пользователе эта вкладка: токен, кэш запросов, черновики. */
function forgetEverything(notice?: string): void {
  setAnonymous(notice);
  queryClient.clear();
  clearDrafts();
}

/** Выход: сервер отзывает сессию и стирает cookie, вкладки забывают всё. */
export async function logout(): Promise<void> {
  try {
    await fetch(new URL('/api/auth/logout', window.location.origin), {
      method: 'POST',
      credentials: 'same-origin',
      headers: { [CSRF_HEADER]: '1' },
    });
  } catch {
    // Нет сети — локально всё равно выходим; cookie истечёт сама, сессию можно завершить из списка устройств.
  }
  forgetEverything();
  broadcast({ type: 'logout' });
}

/** Сессию завершил сервер (refresh отклонён): то же, что выход, но без запроса. */
export function sessionLost(): void {
  if (getSession().status === 'anonymous') return;
  forgetEverything();
  broadcast({ type: 'logout' });
}

/** «Выйти на всех устройствах»: сервер уже отозвал сессии, здесь — локальная уборка. */
export function signedOutEverywhere(notice?: string): void {
  forgetEverything(notice);
  broadcast({ type: 'logout' });
}

let started = false;

/**
 * Запуск при загрузке приложения: подписка на соседние вкладки и восстановление входа
 * по refresh-cookie. Пока идёт проверка, состояние — loading (экраны не мигают формой входа).
 */
export async function startSession(): Promise<void> {
  if (started) return;
  started = true;

  listen((message) => {
    if (message.type === 'logout') {
      if (getSession().status !== 'anonymous') forgetEverything();
    } else {
      setSession(message.accessToken, message.user);
    }
  });

  startProactiveRefresh();
  const restored = await refreshSession();
  if (!restored && getSession().status === 'loading') {
    setAnonymous();
  }
}

/** Только для тестов. */
export function resetLifecycleForTests(): void {
  started = false;
  stopProactiveRefresh();
}
