/** Версия документа — дата редакции «2026-12-01». Показываем по-человечески: «от 1 декабря 2026 г.». */
const editionDate = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', year: 'numeric', timeZone: 'UTC' });

export function describeEdition(version: string): string {
  return /^\d{4}-\d{2}-\d{2}$/.test(version) ? `от ${editionDate.format(new Date(`${version}T00:00:00Z`))}` : version;
}

export const legalKeys = { versions: ['legal', 'versions'] as const, status: ['legal', 'status'] as const };
