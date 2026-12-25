import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';

/**
 * Заглушки входа для `npm run dev:mocks` и тестов. Повторяют контракт openapi/v1.json и коды ошибок бэкенда.
 * Учётные записи для ручной проверки (пароль у всех — correct-horse-battery):
 *   blogger@example.com — блогер, company@example.com — компания,
 *   admin@example.com — админ с 2FA (код 123456, код восстановления aaaaa-bbbbb), moderator@example.com — модератор с 2FA.
 */
type Me = components['schemas']['MeResponse'];

interface MockUser {
  me: Me;
  password: string;
}

export const MOCK_PASSWORD = 'correct-horse-battery';
export const MOCK_TOTP = '123456';
export const MOCK_RECOVERY = 'aaaaa-bbbbb';
export const LEGAL_VERSION = '2026-12-01';

const seed = (): Map<string, MockUser> =>
  new Map(
    (
      [
        ['blogger@example.com', 'blogger', false],
        ['company@example.com', 'company', false],
        ['admin@example.com', 'admin', true],
        ['moderator@example.com', 'moderator', true],
      ] as const
    ).map(([email, role, twoFactorEnabled], index) => [
      email,
      {
        password: MOCK_PASSWORD,
        me: { id: `0190f7a4-0000-7000-8000-00000000000${index + 1}`, email, role, emailConfirmed: true, twoFactorEnabled, hasPassword: true },
      },
    ]),
  );

let users = seed();
/** Действующая редакция оферты; тест может «выпустить» новую — mockNewTermsEdition. */
let termsVersion = LEGAL_VERSION;
/** Какую редакцию оферты принял каждый; по умолчанию — ту, что действовала при регистрации. */
let acceptedTerms = new Map<string, string>();
/** Почему удаление аккаунта откажет: код ошибки бэкенда или null. */
let deleteBlocker: { code: string; title: string } | null = null;
/** Кто «вошёл» по refresh-cookie. Настоящую HttpOnly-cookie заглушка поставить не может — помним в памяти. */
let refreshFor: { email: string; amr: 'pwd' | 'mfa' } | null = null;
let accessCounter = 0;

export function resetAuthMocks(): void {
  users = seed();
  googleOn = false;
  refreshFor = null;
  accessCounter = 0;
  termsVersion = LEGAL_VERSION;
  acceptedTerms = new Map();
  deleteBlocker = null;
}

/** Для тестов: вышла новая редакция оферты — вошедшему нужно её принять. */
export function mockNewTermsEdition(version: string): void {
  termsVersion = version;
}

/** Для тестов: удаление аккаунта упрётся в открытые заказы или деньги на кошельке. */
export function mockDeleteBlocked(code: string, title: string): void {
  deleteBlocker = { code, title };
}

const legalStatus = (email: string) => {
  const accepted = acceptedTerms.get(email) ?? LEGAL_VERSION;
  return {
    termsVersion,
    privacyVersion: LEGAL_VERSION,
    acceptedTermsVersion: accepted,
    acceptedPrivacyVersion: LEGAL_VERSION,
    updateRequired: accepted !== termsVersion,
  };
};

/** Для тестов: начать сеанс так, будто вход уже был (есть refresh-cookie). */
export function mockSignedIn(email = 'blogger@example.com', amr: 'pwd' | 'mfa' = 'pwd'): void {
  refreshFor = { email, amr };
}

/** Аккаунт создан через Google: пароля нет. */
export function mockNoPassword(email: string): void {
  const user = users.get(email);
  if (user) user.me = { ...user.me, hasPassword: false };
}

export const problem = (status: number, code: string, title: string, errors?: Record<string, string[]>) =>
  HttpResponse.json(
    { status, title, code, traceId: '0af7651916cd43dd8448eb211c80319c', ...(errors && { errors }) },
    { status, headers: { 'Content-Type': 'application/problem+json' } },
  );

const issueSession = (user: MockUser, amr: 'pwd' | 'mfa') => {
  refreshFor = { email: user.me.email, amr };
  accessCounter += 1;
  return {
    accessToken: `mock.${user.me.email}.${amr}.${accessCounter}`,
    accessTokenExpiresIn: 600,
    user: user.me,
  };
};

/** Кто стоит за токеном: mock.<email>.<pwd|mfa>.<n>. Токен действует, пока жива «cookie». */
export const caller = (request: Request) => {
  const token = request.headers.get('Authorization')?.replace(/^Bearer /, '') ?? '';
  if (!refreshFor || !token.startsWith('mock.')) return null;
  const parts = token.slice('mock.'.length).split('.');
  parts.pop();
  const amr = parts.pop();
  const email = parts.join('.');
  const user = users.get(email);
  return user && refreshFor.email === email ? { user, amr } : null;
};

export const unauthorized = () => new HttpResponse(null, { status: 401 });

export const json = async (request: Request) => (await request.json()) as Record<string, unknown>;
export const str = (value: unknown) => (typeof value === 'string' ? value : '');

let googleOn = false;
/** Кнопка Google в заглушках: выключена, как на сервере без настроек. */
export const mockGoogle = (on: boolean) => {
  googleOn = on;
};

export const authHandlers = [
  http.get('/api/legal/versions', () => HttpResponse.json({ termsVersion, privacyVersion: LEGAL_VERSION })),

  http.get('/api/me/legal', ({ request }) => {
    const who = caller(request);
    return who ? HttpResponse.json(legalStatus(who.user.me.email)) : unauthorized();
  }),

  http.post('/api/me/legal', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const body = await json(request);
    if (body['termsVersion'] !== termsVersion) {
      return problem(400, 'validation.failed', 'Проверьте поля формы.', {
        termsVersion: ['Пользовательское соглашение обновилось ещё раз. Обновите страницу и прочтите новую редакцию.'],
      });
    }
    acceptedTerms.set(who.user.me.email, termsVersion);
    return HttpResponse.json(legalStatus(who.user.me.email));
  }),

  http.get('/api/me/export', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const body = JSON.stringify({ exportedAt: new Date().toISOString(), account: who.user.me }, null, 2);
    return new HttpResponse(body, {
      headers: {
        'Content-Type': 'application/json',
        'Content-Disposition': `attachment; filename=promobirzha-data-2026-12-07.json; filename*=UTF-8''promobirzha-data-2026-12-07.json`,
      },
    });
  }),

  http.post('/api/me/delete', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const body = await json(request);
    if (body['password'] !== who.user.password) {
      return problem(400, 'validation.failed', 'Проверьте поля формы.', { password: ['Неверный пароль.'] });
    }
    if (who.user.me.twoFactorEnabled && str(body['code']).trim() !== MOCK_TOTP) {
      return problem(400, 'validation.failed', 'Проверьте поля формы.', { code: ['Неверный код.'] });
    }
    if (deleteBlocker) return problem(409, deleteBlocker.code, deleteBlocker.title);
    users.delete(who.user.me.email);
    refreshFor = null;
    return new HttpResponse(null, { status: 204 });
  }),

  http.post('/api/auth/register', async ({ request }) => {
    const body = await json(request);
    const errors: Record<string, string[]> = {};
    if (!/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(str(body['email']))) errors['email'] = ['Введите почту в формате name@example.com.'];
    if (str(body['password']).length < 10) errors['password'] = ['Пароль должен быть не короче 10 символов.'];
    if (body['acceptedTermsVersion'] !== termsVersion) errors['acceptedTermsVersion'] = ['Примите действующую версию соглашения.'];
    if (Object.keys(errors).length > 0) return problem(400, 'validation.failed', 'Проверьте поля формы.', errors);
    return new HttpResponse(null, { status: 202 });
  }),

  http.post('/api/auth/confirm-email', async ({ request }) => {
    const token = str((await json(request))['token']);
    return token.startsWith('expired')
      ? problem(400, 'auth.token_invalid', 'Ссылка недействительна или устарела. Запросите новое письмо.')
      : new HttpResponse(null, { status: 204 });
  }),

  http.post('/api/auth/confirm-email-change', async ({ request }) => {
    const token = str((await json(request))['token']);
    if (token.startsWith('expired')) return problem(400, 'auth.token_invalid', 'Ссылка недействительна или устарела.');
    refreshFor = null;
    return new HttpResponse(null, { status: 204 });
  }),

  http.post('/api/auth/change-email', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const body = await json(request);
    if (body['password'] !== who.user.password) {
      return problem(400, 'validation.failed', 'Проверьте поля формы.', { password: ['Неверный пароль.'] });
    }
    const email = str(body['newEmail']).trim().toLowerCase();
    if (users.has(email)) {
      return problem(400, 'validation.failed', 'Проверьте поля формы.', { newEmail: ['Эта почта уже занята.'] });
    }
    return new HttpResponse(null, { status: 202 });
  }),

  http.post('/api/auth/resend-confirmation', () => new HttpResponse(null, { status: 202 })),
  http.post('/api/auth/forgot-password', () => new HttpResponse(null, { status: 202 })),

  http.post('/api/auth/reset-password', async ({ request }) => {
    const token = str((await json(request))['token']);
    return token.startsWith('expired')
      ? problem(400, 'auth.token_invalid', 'Ссылка недействительна или устарела. Запросите новое письмо.')
      : new HttpResponse(null, { status: 204 });
  }),

  http.get('/api/auth/providers', () => HttpResponse.json({ google: googleOn })),
  // Настоящего Google в заглушках нет: сразу «возвращаемся» — на регистрацию или в аккаунт блогера.
  http.post('/api/auth/google/start', async ({ request }) => {
    if (!request.headers.get('X-CSRF-Protection')) return problem(403, 'csrf.header_missing', 'Запрос без заголовка отклонён.');
    return HttpResponse.json({ url: (await json(request))['accountType'] ? '/login' : '/register?google=new' });
  }),

  http.post('/api/auth/login', async ({ request }) => {
    const body = await json(request);
    const user = users.get(str(body['email']).trim().toLowerCase());
    if (!user || user.password !== body['password']) {
      return problem(401, 'auth.invalid_credentials', 'Неверная почта или пароль.');
    }
    if (user.me.twoFactorEnabled) {
      return HttpResponse.json({ twoFactorRequired: true, challengeToken: `challenge.${user.me.email}`, session: null });
    }
    return HttpResponse.json({ twoFactorRequired: false, challengeToken: null, session: issueSession(user, 'pwd') });
  }),

  http.post('/api/auth/login/2fa', async ({ request }) => {
    const body = await json(request);
    const challenge = str(body['challengeToken']);
    const user = challenge.startsWith('challenge.') ? users.get(challenge.slice('challenge.'.length)) : undefined;
    if (!user) return problem(401, 'auth.challenge_invalid', 'Время на ввод кода вышло. Войдите заново.');
    const code = str(body['code']).trim();
    if (code !== MOCK_TOTP && code !== MOCK_RECOVERY) {
      return problem(401, 'auth.invalid_code', 'Неверный код. Проверьте время на телефоне или введите код восстановления.');
    }
    return HttpResponse.json({ twoFactorRequired: false, challengeToken: null, session: issueSession(user, 'mfa') });
  }),

  http.post('/api/auth/refresh', ({ request }) => {
    if (!request.headers.get('X-CSRF-Protection')) return problem(403, 'csrf.header_missing', 'Запрос без заголовка отклонён.');
    const user = refreshFor ? users.get(refreshFor.email) : undefined;
    if (!refreshFor || !user) return problem(401, 'auth.refresh_invalid', 'Сессия закончилась. Войдите заново.');
    return HttpResponse.json(issueSession(user, refreshFor.amr));
  }),

  http.post('/api/auth/logout', () => {
    refreshFor = null;
    return new HttpResponse(null, { status: 204 });
  }),

  http.get('/api/me', ({ request }) => {
    const who = caller(request);
    return who ? HttpResponse.json(who.user.me) : unauthorized();
  }),

  http.get('/api/auth/sessions', ({ request }) => {
    if (!caller(request)) return unauthorized();
    return HttpResponse.json([
      {
        id: '0190f7a4-1111-7000-8000-000000000001',
        createdAt: '2026-12-01T08:00:00Z',
        lastSeenAt: '2026-12-04T05:10:00Z',
        userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0 Safari/537.36',
        ipAddress: '127.0.0.1',
        current: true,
      },
      {
        id: '0190f7a4-1111-7000-8000-000000000002',
        createdAt: '2026-11-20T10:00:00Z',
        lastSeenAt: '2026-12-02T16:45:00Z',
        userAgent: 'Mozilla/5.0 (iPhone; CPU iPhone OS 19_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/19.1 Mobile/15E148 Safari/604.1',
        ipAddress: '213.230.80.14',
        current: false,
      },
    ]);
  }),

  http.delete('/api/auth/sessions/:sessionId', ({ request }) =>
    caller(request) ? new HttpResponse(null, { status: 204 }) : unauthorized(),
  ),

  http.post('/api/auth/logout-all', ({ request }) => {
    if (!caller(request)) return unauthorized();
    refreshFor = null;
    return new HttpResponse(null, { status: 204 });
  }),

  http.post('/api/auth/change-password', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const body = await json(request);
    if (body['currentPassword'] !== who.user.password) {
      return problem(400, 'validation.failed', 'Проверьте поля формы.', { currentPassword: ['Неверный пароль.'] });
    }
    who.user.password = str(body['newPassword']);
    return new HttpResponse(null, { status: 204 });
  }),

  http.post('/api/auth/2fa/setup', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    if ((await json(request))['password'] !== who.user.password) {
      return problem(400, 'validation.failed', 'Проверьте поля формы.', { password: ['Неверный пароль.'] });
    }
    const secret = 'JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP';
    return HttpResponse.json({
      secret,
      otpauthUri: `otpauth://totp/PromoBirzha%3A${encodeURIComponent(who.user.me.email)}?secret=${secret}&issuer=PromoBirzha&algorithm=SHA1&digits=6&period=30`,
    });
  }),

  http.post('/api/auth/2fa/enable', async ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    if (str((await json(request))['code']) !== MOCK_TOTP) {
      return problem(400, 'validation.failed', 'Проверьте поля формы.', { code: ['Неверный код. Введите 6 цифр из приложения.'] });
    }
    who.user.me = { ...who.user.me, twoFactorEnabled: true };
    return HttpResponse.json({
      recoveryCodes: ['k7m2p-x9q4t', 'r3d8w-h6n2c', 'v5j9b-t2m7k', 'p8x3q-c4w9n', 'm2k6v-j8r3d', 'w9t4h-b5p2x', 'c6n8r-q3k7m', 'h4w2j-v9t5b', 'x7b3n-d2m8q', 'j5r9c-k6w4p'],
    });
  }),

  http.post('/api/auth/2fa/disable', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    who.user.me = { ...who.user.me, twoFactorEnabled: false };
    return new HttpResponse(null, { status: 204 });
  }),

  http.get('/api/admin/access-check', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const staff = who.user.me.role === 'admin' || who.user.me.role === 'moderator';
    return staff && who.amr === 'mfa' ? new HttpResponse(null, { status: 204 }) : new HttpResponse(null, { status: 403 });
  }),
];
