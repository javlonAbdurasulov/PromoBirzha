/**
 * Человек включил «экономию трафика» (Chrome на Android, браузеры с режимом «Лайт»).
 * Тогда ничего не загружаем заранее — только то, что он открыл сам.
 */
export function prefersSavingData(): boolean {
  const connection = (navigator as Navigator & { connection?: { saveData?: boolean } }).connection;
  return connection?.saveData === true;
}
