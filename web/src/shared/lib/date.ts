/**
 * Даты без времени (DateOnly по контракту: "2026-12-08").
 * Никогда не через toISOString(): тот переводит в UTC, и вечером день съезжает.
 */
export function toDateOnly(date: Date): string {
  const y = date.getFullYear();
  const m = String(date.getMonth() + 1).padStart(2, '0');
  const d = String(date.getDate()).padStart(2, '0');
  return `${y}-${m}-${d}`;
}

export function parseDateOnly(value: string): Date {
  const [year, month, day] = value.split('-').map(Number);
  return new Date(year ?? 1970, (month ?? 1) - 1, day ?? 1);
}

const weekdayShort = new Intl.DateTimeFormat('ru-RU', { weekday: 'short' });
const weekdayLong = new Intl.DateTimeFormat('ru-RU', { weekday: 'long' });
const dayMonthShort = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short' });
const dayMonthLong = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long' });

/** «пн» */
export const formatWeekdayShort = (value: string) => weekdayShort.format(parseDateOnly(value));

/** «9 дек.» */
export const formatDayMonthShort = (value: string) => dayMonthShort.format(parseDateOnly(value));

/** «вторник, 8 декабря» */
export const formatWeekdayDayMonth = (value: string) => {
  const date = parseDateOnly(value);
  return `${weekdayLong.format(date)}, ${dayMonthLong.format(date)}`;
};

/** Intl знает только именительный падеж дня недели, а после «на» нужен винительный. */
const WEEKDAY_ACCUSATIVE: Record<string, string> = {
  среда: 'среду',
  пятница: 'пятницу',
  суббота: 'субботу',
};

/** «на субботу, 5 декабря», «на вторник, 8 декабря» */
export const formatOnDate = (value: string) => {
  const date = parseDateOnly(value);
  const weekday = weekdayLong.format(date);
  return `на ${WEEKDAY_ACCUSATIVE[weekday] ?? weekday}, ${dayMonthLong.format(date)}`;
};
