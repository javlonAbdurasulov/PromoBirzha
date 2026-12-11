/** Сколько ждать ответа сервера. Дольше — человек решит, что сайт завис; лучше честно сказать и дать повторить. */
export const REQUEST_TIMEOUT_MS = 20_000;

/** Запрос оборван по таймауту, а не человеком и не уходом со страницы. */
export class RequestTimeoutError extends Error {
  constructor() {
    super('timeout');
    this.name = 'RequestTimeoutError';
  }
}

/**
 * fetch с таймаутом. Обрыв со стороны страницы (TanStack Query отменил запрос) проходит как раньше,
 * а зависший запрос через {@link REQUEST_TIMEOUT_MS} заканчивается {@link RequestTimeoutError}.
 * Без AbortSignal.any: его нет в Safari до 17.4, а сайт открывают с телефонов.
 */
export function withTimeout(fetcher: (request: Request) => Promise<Response>, timeoutMs = REQUEST_TIMEOUT_MS) {
  return async (request: Request): Promise<Response> => {
    const controller = new AbortController();
    let timedOut = false;
    const timer = setTimeout(() => {
      timedOut = true;
      controller.abort();
    }, timeoutMs);
    const forward = () => controller.abort();
    if (request.signal.aborted) controller.abort();
    else request.signal.addEventListener('abort', forward, { once: true });

    try {
      return await fetcher(new Request(request, { signal: controller.signal }));
    } catch (error) {
      if (timedOut) throw new RequestTimeoutError();
      throw error;
    } finally {
      clearTimeout(timer);
      request.signal.removeEventListener('abort', forward);
    }
  };
}
