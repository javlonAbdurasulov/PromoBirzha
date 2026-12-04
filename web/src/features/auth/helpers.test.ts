import { ApiError } from '@/shared/api/problem';
import { loginSchema, registerSchema } from './schemas';
import { describeError, describeWait } from './serverErrors';
import { describeDevice } from './userAgent';

describe('схемы форм', () => {
  it('регистрация требует оба согласия и пароль от 10 символов', () => {
    const result = registerSchema.safeParse({
      accountType: 'blogger',
      email: 'user@example.com',
      password: 'short',
      acceptTerms: false,
      acceptPrivacy: true,
      acceptMarketing: false,
    });

    expect(result.success).toBe(false);
    const fields = result.error?.issues.map((issue) => issue.path.join('.'));
    expect(fields).toEqual(expect.arrayContaining(['password', 'acceptTerms']));
    expect(fields).not.toContain('acceptPrivacy');
  });

  it('пароль не может совпадать с почтой', () => {
    const result = registerSchema.safeParse({
      accountType: 'company',
      email: 'long.address@example.com',
      password: 'long.address@example.com',
      acceptTerms: true,
      acceptPrivacy: true,
      acceptMarketing: false,
    });

    expect(result.error?.issues.map((issue) => issue.path.join('.'))).toEqual(['password']);
  });

  it('почта обрезается от пробелов', () => {
    expect(loginSchema.parse({ email: '  user@example.com ', password: 'x' }).email).toBe('user@example.com');
  });
});

describe('тексты ошибок', () => {
  it('для 429 говорит, сколько ждать', () => {
    const error = new ApiError('problem', 'Слишком много неудачных попыток. Вход временно закрыт.', { status: 429, retryAfterSeconds: 840 });

    expect(describeError(error)).toBe('Слишком много неудачных попыток. Вход временно закрыт. Попробуйте через 14 мин.');
    expect(describeWait(30)).toBe('30 с');
  });
});

describe('describeDevice', () => {
  it.each([
    ['Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0 Safari/537.36', 'Chrome, Windows'],
    ['Mozilla/5.0 (iPhone; CPU iPhone OS 19_1 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/19.1 Mobile/15E148 Safari/604.1', 'Safari, iOS'],
    ['Mozilla/5.0 (Linux; Android 15) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/143.0 YaBrowser/25.10 Mobile Safari/537.36', 'Яндекс Браузер, Android'],
    [null, 'Неизвестное устройство'],
  ])('%s → %s', (userAgent, expected) => {
    expect(describeDevice(userAgent)).toBe(expected);
  });
});
