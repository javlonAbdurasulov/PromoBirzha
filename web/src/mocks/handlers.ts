import { http, HttpResponse } from 'msw';
import { authHandlers } from './auth';
import { catalogHandlers } from './catalog';
import { fileHandlers } from './files';
import { notificationHandlers } from './notifications';
import { paymentHandlers } from './payments';
import { personalPriceHandlers } from './personalPrices';
import { DEMO_COMPANY_ID, portfolioHandlers, profileHandlers } from './profiles';
import { offerHandlers } from './offers';
import { pitchHandlers } from './pitches';
import { reportHandlers } from './reports';
import { savedHandlers } from './saved';
import { statsHandlers } from './stats';
import { taskHandlers } from './tasks';

/**
 * Заглушки API для разработки фронта, пока бэкенд фазы ещё не готов.
 * Повторяют контракт из openapi/v1.json; служебный /health/ready отвечает текстом, как настоящий.
 */
export const handlers = [
  http.get('/health/ready', () => HttpResponse.text('Healthy')),
  ...authHandlers,
  ...profileHandlers,
  ...portfolioHandlers,
  ...fileHandlers,
  ...catalogHandlers,
  ...paymentHandlers,
  ...notificationHandlers,
  ...statsHandlers,
  ...taskHandlers,
  ...savedHandlers,
  ...reportHandlers,
  ...offerHandlers,
  ...pitchHandlers,
  ...personalPriceHandlers(DEMO_COMPANY_ID),
];
