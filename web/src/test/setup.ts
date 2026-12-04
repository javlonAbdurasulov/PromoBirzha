import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { resetAuthMocks } from '@/mocks/auth';
import { server } from '@/mocks/server';
import { queryClient } from '@/shared/api/queryClient';
import { resetLifecycleForTests } from '@/shared/auth/lifecycle';
import { resetSessionForTests } from '@/shared/auth/session';

// В тестах неперехваченный запрос — ошибка: тест не должен ходить в настоящую сеть.
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterEach(() => {
  server.resetHandlers();
  cleanup();
  resetAuthMocks();
  resetSessionForTests();
  resetLifecycleForTests();
  queryClient.clear();
  sessionStorage.clear();
  localStorage.clear();
  window.history.replaceState(null, '', '/');
});
afterAll(() => server.close());
