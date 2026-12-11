import { http, HttpResponse } from 'msw';
import { server } from '@/mocks/server';
import { api } from './client';
import { ApiError, networkError, shouldRefreshAfter } from './problem';
import { RequestTimeoutError, withTimeout } from './timedFetch';

/** fetch, который не отвечает, пока запрос не оборвут. */
const hanging = (request: Request) =>
  new Promise<Response>((_, reject) => {
    request.signal.addEventListener('abort', () => reject(new DOMException('aborted', 'AbortError')));
  });

describe('обрыв связи и зависший сервер', () => {
  afterEach(() => vi.useRealTimers());

  it('зависший запрос заканчивается по таймауту, а не крутится вечно', async () => {
    vi.useFakeTimers();
    const pending = withTimeout(hanging, 1_000)(new Request('http://localhost/api/catalog'));
    const caught = pending.catch((error: unknown) => error);
    await vi.advanceTimersByTimeAsync(1_000);
    expect(await caught).toBeInstanceOf(RequestTimeoutError);
  });

  it('уход со страницы обрывает запрос как обычно — это не таймаут', async () => {
    const controller = new AbortController();
    const pending = withTimeout(hanging, 60_000)(new Request('http://localhost/api/catalog', { signal: controller.signal }));
    controller.abort();
    const error = await pending.catch((e: unknown) => e);
    expect(error).not.toBeInstanceOf(RequestTimeoutError);
  });

  it('чтение без ответа — «нет связи», повторять можно', async () => {
    server.use(http.get('/api/market', () => HttpResponse.error()));
    const error = await api.GET('/api/market').catch((e: unknown) => e);
    expect(error).toBeInstanceOf(ApiError);
    expect((error as ApiError).uncertain).toBe(false);
    expect((error as ApiError).message).toMatch(/Нет связи с сервером/);
    expect(shouldRefreshAfter(error)).toBe(false);
  });

  it('действие без ответа — «не знаем, выполнилось ли», данные надо перечитать', async () => {
    server.use(http.post('/api/orders/:orderId/accept', () => HttpResponse.error()));
    const error = await api
      .POST('/api/orders/{orderId}/accept', { params: { path: { orderId: '0190f7a4-0000-7000-8000-000000000099' } } })
      .catch((e: unknown) => e);
    expect((error as ApiError).uncertain).toBe(true);
    expect((error as ApiError).message).toMatch(/не знаем, успело ли действие выполниться/);
    expect(shouldRefreshAfter(error)).toBe(true);
  });

  it('сервер долго не отвечает на чтение — так и говорим', () => {
    expect(networkError({ method: 'GET', timedOut: true }).message).toMatch(/долго не отвечает/);
  });
});
