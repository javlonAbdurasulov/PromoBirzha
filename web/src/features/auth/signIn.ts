import { broadcast, setSession } from '@/shared/auth';
import type { AuthSession } from '@/shared/api/types';

/** Вход состоялся: токен в память вкладки и соседним вкладкам. Переход делает GuestOnly. */
export function signIn(session: AuthSession): void {
  setSession(session.accessToken, session.user);
  broadcast({ type: 'session', accessToken: session.accessToken, user: session.user });
}
