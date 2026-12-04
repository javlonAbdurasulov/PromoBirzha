/**
 * Ошибки API по общему контракту: ProblemDetails (RFC 9457) с traceId, машинным code
 * и errors (ключ — camelCase-путь поля). Разбираются в одном месте и превращаются в ApiError.
 */
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  traceId?: string;
  code?: string;
  errors?: Record<string, string[]>;
}

export type ApiErrorKind = 'problem' | 'network' | 'unexpected';

export class ApiError extends Error {
  readonly kind: ApiErrorKind;
  readonly status: number | undefined;
  readonly code: string | undefined;
  readonly traceId: string | undefined;
  readonly fieldErrors: Record<string, string[]>;
  /** Сколько секунд подождать (заголовок Retry-After у 429). */
  readonly retryAfterSeconds: number | undefined;

  constructor(
    kind: ApiErrorKind,
    message: string,
    details: {
      status?: number;
      code?: string;
      traceId?: string;
      fieldErrors?: Record<string, string[]>;
      retryAfterSeconds?: number;
    } = {},
  ) {
    super(message);
    this.name = 'ApiError';
    this.kind = kind;
    this.status = details.status;
    this.code = details.code;
    this.traceId = details.traceId;
    this.fieldErrors = details.fieldErrors ?? {};
    this.retryAfterSeconds = details.retryAfterSeconds;
  }
}

const isRecord = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

const asString = (value: unknown): string | undefined => (typeof value === 'string' ? value : undefined);

function readFieldErrors(value: unknown): Record<string, string[]> {
  if (!isRecord(value)) return {};
  const result: Record<string, string[]> = {};
  for (const [field, messages] of Object.entries(value)) {
    if (Array.isArray(messages)) {
      result[field] = messages.filter((m): m is string => typeof m === 'string');
    }
  }
  return result;
}

/** Текст для человека: без внутренних деталей сервера. */
function messageFor(status: number): string {
  if (status === 401) return 'Нужно войти в аккаунт.';
  if (status === 403) return 'Недостаточно прав для этого действия.';
  if (status === 404) return 'Не нашли то, что вы ищете.';
  if (status === 409 || status === 412) return 'Данные изменились. Обновите страницу и попробуйте снова.';
  if (status === 429) return 'Слишком много запросов. Подождите немного.';
  if (status >= 500) return 'На сервере что-то пошло не так. Мы уже видим ошибку.';
  return 'Не удалось выполнить запрос.';
}

export async function toApiError(response: Response): Promise<ApiError> {
  let body: unknown;
  try {
    body = await response.clone().json();
  } catch {
    body = undefined;
  }

  const problem = isRecord(body) ? body : {};
  const code = asString(problem['code']);
  const retryAfter = Number(response.headers.get('Retry-After'));
  const details = {
    status: response.status,
    fieldErrors: readFieldErrors(problem['errors']),
    ...(code !== undefined && { code }),
    ...(asString(problem['traceId']) !== undefined && { traceId: asString(problem['traceId']) as string }),
    ...(Number.isFinite(retryAfter) && retryAfter > 0 && { retryAfterSeconds: retryAfter }),
  };

  // Наши ошибки с кодом (4xx) несут текст для человека. Тексты 5xx не показываем: там могут быть детали сервера.
  const title = asString(problem['title']);
  const message = code !== undefined && title && response.status < 500 ? title : messageFor(response.status);
  return new ApiError('problem', message, details);
}

export function networkError(): ApiError {
  return new ApiError('network', 'Нет связи с сервером. Проверьте интернет и попробуйте ещё раз.');
}
