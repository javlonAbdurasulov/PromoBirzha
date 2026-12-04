import type { DateRange } from '@/shared/api/types';
import { parseDateOnly, toDateOnly } from '@/shared/lib/date';

/** «Сегодня» у блогера: в его часовом поясе, а не в поясе браузера. */
export function todayIn(timeZone: string, now: Date = new Date()): string {
  try {
    return new Intl.DateTimeFormat('en-CA', { timeZone, year: 'numeric', month: '2-digit', day: '2-digit' }).format(now);
  } catch {
    return toDateOnly(now);
  }
}

export function addDays(day: string, count: number): string {
  const date = parseDateOnly(day);
  date.setDate(date.getDate() + count);
  return toDateOnly(date);
}

/** Периоды → множество дней «YYYY-MM-DD». Даты сравниваются строками: формат ISO сортируется правильно. */
export function expandRanges(ranges: readonly DateRange[]): Set<string> {
  const days = new Set<string>();
  for (const range of ranges) {
    for (let day = range.from; day <= range.to; day = addDays(day, 1)) {
      days.add(day);
    }
  }
  return days;
}

/** Дни → периоды: соседние дни склеиваются, как это делает и сервер. */
export function compressDays(days: Iterable<string>): DateRange[] {
  const sorted = [...days].sort();
  const ranges: DateRange[] = [];
  for (const day of sorted) {
    const last = ranges.at(-1);
    if (last && addDays(last.to, 1) === day) {
      last.to = day;
    } else {
      ranges.push({ from: day, to: day });
    }
  }
  return ranges;
}

export interface MonthCell {
  day: string;
  /** Номер дня недели с понедельника: 0 — пн, 6 — вс. */
  weekday: number;
}

/** Дни месяца, в котором лежит `anyDay`, с днями недели — для сетки календаря. */
export function monthDays(anyDay: string): MonthCell[] {
  const first = parseDateOnly(anyDay);
  first.setDate(1);
  const cells: MonthCell[] = [];
  const month = first.getMonth();
  for (const date = new Date(first); date.getMonth() === month; date.setDate(date.getDate() + 1)) {
    cells.push({ day: toDateOnly(date), weekday: (date.getDay() + 6) % 7 });
  }
  return cells;
}

const rangeDay = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long' });

/** «9–12 декабря», «31 декабря – 2 января», «15 декабря». */
export function formatRange(range: DateRange): string {
  const from = parseDateOnly(range.from);
  const to = parseDateOnly(range.to);
  if (range.from === range.to) return rangeDay.format(from);
  if (from.getMonth() === to.getMonth() && from.getFullYear() === to.getFullYear()) {
    return `${from.getDate()}–${rangeDay.format(to)}`;
  }
  return `${rangeDay.format(from)} – ${rangeDay.format(to)}`;
}
