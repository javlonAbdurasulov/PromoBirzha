import { http, HttpResponse } from 'msw';
import { authApi } from '@/features/auth/authApi';
import { mockSignedIn } from '@/mocks/auth';
import { server } from '@/mocks/server';
import { queryClient } from '@/shared/api/queryClient';
import type { Me } from '@/shared/api/types';
import { refreshSession } from './refresh';
import { getAccessToken, getSession, getSessionVersion, setSession } from './session';

const blogger: Me = {
  id: '0190f7a4-0000-7000-8000-000000000001',
  email: 'blogger@example.com',
  role: 'blogger',
  emailConfirmed: true,
  twoFactorEnabled: false,
  hasPassword: true,
};

function countRefreshes() {
  let count = 0;
  server.events.on('request:start', ({ request }) => {
    if (new URL(request.url).pathname === '/api/auth/refresh') count += 1;
  });
  return () => count;
}

afterEach(() => {
  server.events.removeAllListeners();
});

describe('тихий refresh', () => {
  it('параллельные запросы с истёкшим токеном делают один refresh и оба доходят до ответа', async () => {
    mockSignedIn();
    setSession('expired-token', blogger);
    const refreshes = countRefreshes();

    const [first, second] = await Promise.all([authApi.me(), authApi.me()]);

    expect(first.email).toBe('blogger@example.com');
    expect(second.email).toBe('blogger@example.com');
    expect(refreshes()).toBe(1);
    expect(getAccessToken()).toMatch(/^mock\./);
  });

  it('не обновляет токен, если другая вкладка уже прислала новый', async () => {
    setSession('old-token', blogger);
    const seen = getSessionVersion();
    const refreshes = countRefreshes();

    // Пока эта вкладка ждала блокировку, соседняя обновила токен и прислала его через BroadcastChannel.
    setSession('fresh-from-other-tab', blogger);

    await expect(refreshSession(seen)).resolves.toBe(true);
    expect(refreshes()).toBe(0);
    expect(getAccessToken()).toBe('fresh-from-other-tab');
  });

  it('ждёт Web Lock, чтобы вкладки обновляли токен по очереди', async () => {
    mockSignedIn();
    const request = vi.fn((_name: string, callback: () => Promise<boolean>) => callback());
    vi.stubGlobal('navigator', { ...navigator, locks: { request } });

    try {
      await expect(refreshSession()).resolves.toBe(true);
      expect(request).toHaveBeenCalledWith('promobirzha-auth-refresh', expect.any(Function));
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it('если refresh отклонён — выходит и чистит кэш', async () => {
    setSession('expired-token', blogger);
    queryClient.setQueryData(['private'], { secret: 'данные прошлого пользователя' });

    await expect(authApi.me()).rejects.toMatchObject({ status: 401 });

    expect(getSession()).toEqual({ status: 'anonymous' });
    expect(getAccessToken()).toBeNull();
    expect(queryClient.getQueryData(['private'])).toBeUndefined();
  });

  it('refresh отправляет CSRF-заголовок', async () => {
    let header: string | null = null;
    server.use(
      http.post('/api/auth/refresh', ({ request }) => {
        header = request.headers.get('X-CSRF-Protection');
        return new HttpResponse(null, { status: 401 });
      }),
    );

    await refreshSession();

    expect(header).toBe('1');
  });
});
