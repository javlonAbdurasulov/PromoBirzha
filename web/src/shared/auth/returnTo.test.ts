import { loginPath, safeReturnTo } from './returnTo';

describe('safeReturnTo', () => {
  it.each([
    ['/account/security', '/account/security'],
    ['/blogger?tab=prices#calendar', '/blogger?tab=prices#calendar'],
  ])('пропускает внутренний путь %s', (raw, expected) => {
    expect(safeReturnTo(raw)).toBe(expected);
  });

  it.each([
    'https://evil.com',
    '//evil.com',
    '/\\evil.com',
    'javascript:alert(1)',
    'evil.com/path',
    '',
    null,
    '/login?returnTo=/admin',
  ])('уводит на главную вместо %s', (raw) => {
    expect(safeReturnTo(raw)).toBe('/');
  });

  it('берёт запасной путь, если передан', () => {
    expect(safeReturnTo('//evil.com', '/blogger')).toBe('/blogger');
  });
});

describe('loginPath', () => {
  it('кодирует путь возврата', () => {
    expect(loginPath('/account/security?x=1')).toBe('/login?returnTo=%2Faccount%2Fsecurity%3Fx%3D1');
    expect(loginPath('/')).toBe('/login');
  });
});
