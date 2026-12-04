import { refreshSession } from './refresh';
import { sessionLost } from './lifecycle';
import { getAccessToken, getSessionVersion } from './session';

/** Эндпоинты без access-токена: на их 401 обновлять нечего, это ответ по существу (неверный пароль и т. п.). */
const ANONYMOUS_PATHS = new Set([
  '/api/auth/register',
  '/api/auth/confirm-email',
  '/api/auth/confirm-email-change',
  '/api/auth/resend-confirmation',
  '/api/auth/login',
  '/api/auth/login/2fa',
  '/api/auth/refresh',
  '/api/auth/logout',
  '/api/auth/forgot-password',
  '/api/auth/reset-password',
]);

const isAnonymous = (request: Request) => ANONYMOUS_PATHS.has(new URL(request.url).pathname);

function withToken(request: Request): Request {
  const token = getAccessToken();
  if (token && !isAnonymous(request)) {
    request.headers.set('Authorization', `Bearer ${token}`);
  }
  return request;
}

/**
 * fetch для типизированного клиента: добавляет access-токен, а на 401 один раз обновляет его
 * и повторяет запрос. Тело запроса копируется заранее, потому что после отправки его не прочитать.
 * Если обновить не вышло — сессия закончилась: вкладки выходят, человек увидит форму входа.
 */
export async function authFetch(request: Request): Promise<Response> {
  const retry = request.clone();
  const seenVersion = getSessionVersion();
  const response = await fetch(withToken(request));

  if (response.status !== 401 || isAnonymous(request)) {
    return response;
  }

  if (!(await refreshSession(seenVersion))) {
    sessionLost();
    return response;
  }

  return fetch(withToken(retry));
}
