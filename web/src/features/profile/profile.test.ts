import { addDays, compressDays, expandRanges, formatRange, monthDays } from './calendar';
import { todayInTashkent } from '@/shared/lib/date';
import { groupDigits, minorToSums, sumsToMinor } from './money';
import { priceTerms } from './stats';

describe('деньги в сумах', () => {
  it('сумы → минимальные единицы строкой, без потери точности', () => {
    expect(sumsToMinor('1 200 000')).toBe('120000000');
    expect(sumsToMinor('9999999999999')).toBe('999999999999900');
  });

  it('отказывает в нуле, дробях и мусоре', () => {
    expect(sumsToMinor('0')).toBeNull();
    expect(sumsToMinor('12,5')).toBeNull();
    expect(sumsToMinor('')).toBeNull();
    expect(sumsToMinor('99999999999999')).toBeNull();
  });

  it('обратно и с разрядами', () => {
    expect(minorToSums('120000000')).toBe('1200000');
    expect(groupDigits('1200000')).toBe('1 200 000');
    expect(groupDigits('12a3')).toBe('123');
  });
});

describe('календарь', () => {
  it('сегодня — по Ташкенту, а не по часам браузера', () => {
    const lateEvening = new Date('2026-12-05T20:30:00Z');
    expect(todayInTashkent(lateEvening)).toBe('2026-12-06');
  });

  it('периоды ↔ дни, соседние дни склеиваются', () => {
    const days = expandRanges([
      { from: '2026-12-30', to: '2027-01-02' },
      { from: '2027-01-03', to: '2027-01-03' },
    ]);
    expect(days.size).toBe(5);
    expect(compressDays([...days, '2027-01-10'])).toEqual([
      { from: '2026-12-30', to: '2027-01-03' },
      { from: '2027-01-10', to: '2027-01-10' },
    ]);
  });

  it('сетка месяца начинается с нужного дня недели', () => {
    const cells = monthDays('2026-12-15');
    expect(cells).toHaveLength(31);
    expect(cells[0]).toEqual({ day: '2026-12-01', weekday: 1 });
    expect(addDays('2026-02-28', 1)).toBe('2026-03-01');
  });

  it('подписи периодов', () => {
    expect(formatRange({ from: '2026-12-09', to: '2026-12-12' })).toBe('9–12 декабря');
    expect(formatRange({ from: '2026-12-31', to: '2027-01-02' })).toBe('31 декабря – 2 января');
  });
});

describe('условия цены', () => {
  const price = (pinHours: number | null, keepDays: number | null) => ({
    format: 'post' as const,
    price: { amount: '120000000', currency: 'UZS' },
    pinHours,
    keepDays,
    note: null,
    dailyLimit: 1,
  });

  it('0 часов — без закрепа, 0 дней — не удалять никогда', () => {
    expect(priceTerms('telegram', price(24, 7))).toBe('Пост в канале, закреп 24 ч, не удалять 7 дней');
    expect(priceTerms('telegram', price(0, 0))).toBe('Пост в канале, не удалять никогда');
    expect(priceTerms('telegram', price(null, null))).toBe('Пост в канале');
  });

  it('наличная часть видна в условиях', () => {
    const withCash = { ...price(null, null), cash: { amount: '40000000', currency: 'UZS' } };
    expect(priceTerms('telegram', withCash)).toMatch(/^Пост в канале, из цены 400\sтыс\.\sсум наличными$/);
  });
});
