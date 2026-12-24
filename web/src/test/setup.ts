import '@testing-library/jest-dom/vitest';
import { cleanup, configure } from '@testing-library/react';
import { resetAuthMocks } from '@/mocks/auth';
import { resetNotificationMocks } from '@/mocks/notifications';
import { resetPaymentMocks } from '@/mocks/payments';
import { resetProfileMocks } from '@/mocks/profiles';
import { server } from '@/mocks/server';
import { resetOfferMocks } from '@/mocks/offers';
import { resetPitchMocks } from '@/mocks/pitches';
import { resetReportMocks } from '@/mocks/reports';
import { resetSavedMocks } from '@/mocks/saved';
import { resetTaskMocks } from '@/mocks/tasks';
import { queryClient } from '@/shared/api/queryClient';
import { resetLifecycleForTests } from '@/shared/auth/lifecycle';
import { resetSessionForTests } from '@/shared/auth/session';
import { configureOrderHub } from '@/shared/realtime/orderHub';
import { fakeHubFactory, resetFakeHub } from './fakeHub';

// findBy*/waitFor ждут до 5 секунд, а не 1: на загруженной машине (много потоков vitest, jsdom в каждом)
// первая загрузка экрана иногда дольше секунды, и тест падал, хотя экран бы появился. Быстрые тесты не замедляются.
configure({ asyncUtilTimeout: 5000 });

// jsdom не умеет прокручивать: каталог прокручивает список к началу при смене страницы.
Element.prototype.scrollIntoView = () => undefined;
window.scrollTo = () => undefined;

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
  resetTaskMocks();
  resetSavedMocks();
  resetReportMocks();
  resetOfferMocks();
  resetPitchMocks();
  resetSessionForTests();
  resetLifecycleForTests();
  queryClient.clear();
  sessionStorage.clear();
  localStorage.clear();
  window.history.replaceState(null, '', '/');
});
afterAll(() => server.close());
