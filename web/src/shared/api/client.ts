import createClient, { type Middleware } from 'openapi-fetch';
import { networkError, toApiError } from './problem';
import type { paths } from './schema';

/**
 * Типизированный клиент API. Типы генерируются из openapi/v1.json (npm run api:generate),
 * руками DTO не описываются. Базовый адрес пустой: фронт и API на одном домене (same-origin).
 */
const throwOnError: Middleware = {
  async onResponse({ response }) {
    if (!response.ok) {
      throw await toApiError(response);
    }
    return response;
  },
  onError() {
    return networkError();
  },
};

export const api = createClient<paths>({
  baseUrl: window.location.origin,
  credentials: 'same-origin',
});

api.use(throwOnError);
