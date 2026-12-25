import { http, HttpResponse } from 'msw';
import { server } from '@/mocks/server';
import type { Me } from '@/shared/api/types';
import { startProactiveRefresh, stopProactiveRefresh, tokenExpiresAt } from './proactive';
import { getAccessToken, setSession } from './session';

const user: Me = {
  id: '0190f7a4-0000-7000-8000-000000000009',
  email: 'company@example.com',
  role: 'company',
  emailConfirmed: true,
  twoFactorEnabled: false,
  hasPassword: true,
};

const jwt = (expSeconds: number) =>
  `h.${btoa(JSON.stringify({ sub: user.id, exp: expSeconds })).replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_')}.s`;

afterEach(() => {
  stopProactiveRefresh();
  vi.useRealTimers();
});

describe('проактивное обновление токена', () => {
  it('читает срок из JWT и не падает на чужом формате', () => {
    expect(tokenExpiresAt(jwt(1_800_000_000))).toBe(1_800_000_000_000);
    expect(tokenExpiresAt('mock.token')).toBeNull();
    expect(tokenExpiresAt('')).toBeNull();
  });

  it('обновляет токен за минуту до истечения, не дожидаясь 401', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout', 'Date'] });
    const now = Date.now();
    let refreshed = 0;
    server.use(
      http.post('/api/auth/refresh', () => {
        refreshed += 1;
        return HttpResponse.json({ accessToken: 'fresh-token', accessTokenExpiresIn: 600, user });
      }),
    );

    setSession(jwt(Math.floor(now / 1000) + 600), user);
    startProactiveRefresh();

    await vi.advanceTimersByTimeAsync(520_000);
    expect(refreshed).toBe(0);

    await vi.advanceTimersByTimeAsync(30_000);
    await vi.waitFor(() => expect(getAccessToken()).toBe('fresh-token'));
    expect(refreshed).toBe(1);
  });
});
