import { useEffect, useState } from 'react';
import { useLocation, useNavigate } from 'react-router';

const TOKEN_PATTERN = /^[A-Za-z0-9_-]{20,200}$/;

export function parseToken(hash: string): string | null {
  const token = new URLSearchParams(hash.replace(/^#/, '')).get('token');
  return token && TOKEN_PATTERN.test(token) ? token : null;
}

/**
 * Токен из ссылки в письме: /confirm-email#token=…
 * Фрагмент (после #) не уходит на сервер и в Referer. Прочитав токен, убираем его из адресной строки,
 * чтобы он не остался в истории браузера.
 */
export function useTokenFromHash(): string | null {
  const location = useLocation();
  const navigate = useNavigate();
  const [token] = useState(() => parseToken(location.hash));

  useEffect(() => {
    if (location.hash) {
      void navigate({ pathname: location.pathname, search: location.search }, { replace: true, state: location.state });
    }
  }, [location.hash, location.pathname, location.search, location.state, navigate]);

  return token;
}
