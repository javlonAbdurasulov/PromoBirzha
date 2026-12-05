import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { resetAuthMocks } from '@/mocks/auth';
import { resetPaymentMocks } from '@/mocks/payments';
import { resetProfileMocks } from '@/mocks/profiles';
import { server } from '@/mocks/server';
import { queryClient } from '@/shared/api/queryClient';
import { resetLifecycleForTests } from '@/shared/auth/lifecycle';
import { resetSessionForTests } from '@/shared/auth/session';

// jsdom не умеет прокручивать: каталог прокручивает список к началу при смене страницы.
Element.prototype.scrollIntoView = () => undefined;

// В тестах неперехваченный запрос — ошибка: тест не должен ходить в настоящую сеть.
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
afterEach(() => {
  server.resetHandlers();
  cleanup();
  resetAuthMocks();
  resetProfileMocks();
  resetPaymentMocks();
  resetSessionForTests();
  resetLifecycleForTests();
  queryClient.clear();
  sessionStorage.clear();
  localStorage.clear();
  window.history.replaceState(null, '', '/');
});
afterAll(() => server.close());
