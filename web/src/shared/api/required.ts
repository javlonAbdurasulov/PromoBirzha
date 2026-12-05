/** Ответ по контракту с телом, но тела нет — это ошибка сервера, а не «пустое значение». */
export function required<T>(data: T | undefined): T {
  if (data === undefined) {
    throw new Error('Сервер ответил без тела, хотя по контракту оно есть.');
  }
  return data;
}

/** Число из контракта: ASP.NET описывает int как «number | string». На деле приходит number. */
export function toNumber(value: number | string | null | undefined): number | null {
  if (value === null || value === undefined) return null;
  const parsed = typeof value === 'number' ? value : Number(value);
  return Number.isFinite(parsed) ? parsed : null;
}
