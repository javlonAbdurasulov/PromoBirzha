import { formatDayMonthShort, formatOnDate, formatWeekdayDayMonth, parseDateOnly, toDateOnly } from './date';

describe('даты без времени', () => {
  it('берут местную дату, а не UTC (иначе вечером день сдвигается)', () => {
    expect(toDateOnly(new Date(2026, 11, 31, 23, 30))).toBe('2026-12-31');
  });

  it('туда и обратно без сдвига', () => {
    expect(toDateOnly(parseDateOnly('2026-12-08'))).toBe('2026-12-08');
  });

  it('форматируются для людей', () => {
    expect(formatDayMonthShort('2026-12-09')).toBe('9 дек.');
    expect(formatWeekdayDayMonth('2026-12-08')).toBe('вторник, 8 декабря');
  });
});

describe('formatOnDate', () => {
  it.each([
    ['2026-12-07', 'на понедельник, 7 декабря'],
    ['2026-12-08', 'на вторник, 8 декабря'],
    ['2026-12-09', 'на среду, 9 декабря'],
    ['2026-12-10', 'на четверг, 10 декабря'],
    ['2026-12-11', 'на пятницу, 11 декабря'],
    ['2026-12-12', 'на субботу, 12 декабря'],
    ['2026-12-13', 'на воскресенье, 13 декабря'],
  ])('%s → %s', (date, expected) => {
    expect(formatOnDate(date)).toBe(expected);
  });
});
