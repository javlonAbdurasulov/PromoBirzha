import type { FieldValues, Path, UseFormSetError } from 'react-hook-form';
import { ApiError } from '@/shared/api/problem';

/**
 * Ошибки сервера по полям (ProblemDetails.errors) — к нужным полям формы.
 * Возвращает текст для общего сообщения над формой: ошибка без поля или поле, которого нет в форме.
 */
export function applyServerErrors<T extends FieldValues>(
  error: unknown,
  setError: UseFormSetError<T>,
  fields: readonly Path<T>[],
): string | null {
  if (!(error instanceof ApiError)) {
    return 'Что-то пошло не так. Попробуйте ещё раз.';
  }

  const leftovers: string[] = [];
  let mapped = false;
  for (const [field, messages] of Object.entries(error.fieldErrors)) {
    const text = messages.join(' ');
    const target = fields.find((name) => name === field);
    if (target) {
      setError(target, { type: 'server', message: text }, { shouldFocus: !mapped });
      mapped = true;
    } else {
      leftovers.push(text);
    }
  }

  if (leftovers.length > 0) return leftovers.join(' ');
  return mapped ? null : describeError(error);
}

/** Текст ошибки для человека; для 429 — сколько ждать. */
export function describeError(error: unknown): string {
  if (!(error instanceof ApiError)) return 'Что-то пошло не так. Попробуйте ещё раз.';
  if (error.status === 429 && error.retryAfterSeconds) {
    return `${error.message} Попробуйте через ${describeWait(error.retryAfterSeconds)}.`;
  }
  return error.message;
}

export function describeWait(seconds: number): string {
  if (seconds < 60) return `${seconds} с`;
  return `${Math.ceil(seconds / 60)} мин`;
}
