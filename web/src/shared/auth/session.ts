import { useSyncExternalStore } from 'react';
import type { Me } from '@/shared/api/types';

/**
 * Состояние входа вкладки. Access-токен живёт только здесь, в памяти:
 * ни localStorage, ни sessionStorage — XSS не вытащит его из хранилища, а после перезагрузки
 * его восстанавливает тихий refresh по HttpOnly-cookie.
 */
export type SessionState =
  | { status: 'loading' }
  | { status: 'anonymous'; /** Почему человек оказался на входе: «Вы вышли на всех устройствах». */ notice?: string }
  | { status: 'authenticated'; user: Me };

let state: SessionState = { status: 'loading' };
let accessToken: string | null = null;
/** Растёт при каждой смене токена: по нему вкладка понимает, что токен уже обновили без неё. */
let version = 0;
const listeners = new Set<() => void>();

const notify = () => listeners.forEach((listener) => listener());

export function getSession(): SessionState {
  return state;
}

export function getAccessToken(): string | null {
  return accessToken;
}

export function getSessionVersion(): number {
  return version;
}

export function setSession(token: string, user: Me): void {
  accessToken = token;
  version += 1;
  state = { status: 'authenticated', user };
  notify();
}

export function updateUser(user: Me): void {
  if (state.status !== 'authenticated') return;
  state = { status: 'authenticated', user };
  notify();
}

export function setAnonymous(notice?: string): void {
  accessToken = null;
  version += 1;
  state = notice ? { status: 'anonymous', notice } : { status: 'anonymous' };
  notify();
}

export function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

export function useSession(): SessionState {
  return useSyncExternalStore(subscribe, getSession, getSession);
}

/** Только для тестов: вернуть модуль в исходное состояние. */
export function resetSessionForTests(): void {
  accessToken = null;
  version = 0;
  state = { status: 'loading' };
  notify();
}
