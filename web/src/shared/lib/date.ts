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

/**
 * Время платформы. Все даты и часы — по Ташкенту, где бы ни открыли сайт: «сегодня», сроки, время сообщений.
 * Свой часовой пояс никто не настраивает (ADR 0020).
 */
export const PLATFORM_TIME_ZONE = 'Asia/Tashkent';

const tashkentDay = new Intl.DateTimeFormat('en-CA', {
  timeZone: PLATFORM_TIME_ZONE,
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
});

/** День момента времени по Ташкенту: «2026-12-08». */
export const tashkentDayOf = (moment: Date): string => tashkentDay.format(moment);

/** «Сегодня» по Ташкенту, а не по часам браузера. */
export const todayInTashkent = (now: Date = new Date()): string => tashkentDayOf(now);

export function parseDateOnly(value: string): Date {
  const [year, month, day] = value.split('-').map(Number);
  return new Date(year ?? 1970, (month ?? 1) - 1, day ?? 1);
}

/** Дни от `a` до `b` включительно («YYYY-MM-DD»), в любом порядке концов. */
export function daysBetween(a: string, b: string): string[] {
  const [from, to] = a <= b ? [a, b] : [b, a];
  const days: string[] = [];
  for (const date = parseDateOnly(from); toDateOnly(date) <= to; date.setDate(date.getDate() + 1)) {
    days.push(toDateOnly(date));
  }
  return days;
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
