import { networkError, toApiError } from './problem';

export type HealthStatus = 'Healthy' | 'Degraded' | 'Unhealthy';

/**
 * /health/ready — служебный эндпоинт: отвечает текстом, а не JSON, и намеренно не входит в OpenAPI.
 * Поэтому здесь обычный fetch. Все бизнес-эндпоинты ходят только через типизированный `api`.
 */
export async function fetchReadiness(signal?: AbortSignal): Promise<HealthStatus> {
  let response: Response;
  try {
    response = await fetch(new URL('/health/ready', window.location.origin), {
      signal: signal ?? null,
      headers: { Accept: 'text/plain' },
    });
  } catch (error) {
    if (error instanceof DOMException && error.name === 'AbortError') throw error;
    throw networkError();
  }

  const body = await response.text();
  const text = body.trim();
  if (text === 'Healthy' || text === 'Degraded' || text === 'Unhealthy') {
    return text;
  }
  // Тело уже прочитано, поэтому для разбора ProblemDetails (traceId!) отдаём его копию.
  throw await toApiError(new Response(body, { status: response.status, headers: response.headers }));
}
