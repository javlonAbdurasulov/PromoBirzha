import '@testing-library/jest-dom/vitest';
import { cleanup } from '@testing-library/react';
import { resetAuthMocks } from '@/mocks/auth';
import { resetNotificationMocks } from '@/mocks/notifications';
import { resetPaymentMocks } from '@/mocks/payments';
import { resetProfileMocks } from '@/mocks/profiles';
import { server } from '@/mocks/server';
import { queryClient } from '@/shared/api/queryClient';
import { resetLifecycleForTests } from '@/shared/auth/lifecycle';
import { resetSessionForTests } from '@/shared/auth/session';
import { configureOrderHub } from '@/shared/realtime/orderHub';
import { fakeHubFactory, resetFakeHub } from './fakeHub';

// jsdom не умеет прокручивать: каталог прокручивает список к началу при смене страницы.
Element.prototype.scrollIntoView = () => undefined;

// В тестах неперехваченный запрос — ошибка: тест не должен ходить в настоящую сеть.
beforeAll(() => server.listen({ onUnhandledRequest: 'error' }));
// Вместо SignalR — подделка: тесты сами присылают события хаба.
beforeEach(() => configureOrderHub(fakeHubFactory));
afterEach(() => {
  server.resetHandlers();
  cleanup();
  configureOrderHub(null);
  resetFakeHub();
  resetAuthMocks();
  resetProfileMocks();
  resetPaymentMocks();
  resetNotificationMocks();
  resetSessionForTests();
  resetLifecycleForTests();
  queryClient.clear();
  sessionStorage.clear();
  localStorage.clear();
  window.history.replaceState(null, '', '/');
});
afterAll(() => server.close());
