/**
 * Куда вернуть человека после входа. Только внутренний путь этого же сайта:
 * `?returnTo=https://evil.com`, `//evil.com`, `/\evil.com` и `javascript:` дают главную (защита от open redirect).
 */
export function safeReturnTo(raw: string | null | undefined, fallback = '/'): string {
  if (!raw || !raw.startsWith('/') || raw.startsWith('//') || raw.startsWith('/\\')) {
    return fallback;
  }

  try {
    const base = window.location.origin;
    const url = new URL(raw, base);
    if (url.origin !== base) return fallback;
    const path = `${url.pathname}${url.search}${url.hash}`;
    return path.startsWith('/login') ? fallback : path;
  } catch {
    return fallback;
  }
}

/** Ссылка на вход с возвратом на текущую страницу. */
export function loginPath(returnTo?: string): string {
  if (!returnTo || returnTo === '/') return '/login';
  return `/login?returnTo=${encodeURIComponent(returnTo)}`;
}
