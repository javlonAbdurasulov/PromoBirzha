import { formatMoney, formatMoneyCompact, formatPrice, minorUnitDigits, toDecimalString } from './formatMoney';

/** Intl ставит неразрывные пробелы; для сравнения приводим к обычным. */
const plain = (text: string) => text.replace(/\s/g, ' ');

describe('formatMoney', () => {
  it('UZS: 100 000 тийинов — это 1 000 сум', () => {
    expect(plain(formatMoney({ amount: '100000', currency: 'UZS' }))).toBe('1 000 сум');
  });

  it('показывает тийины, только если они есть', () => {
    expect(plain(formatMoney({ amount: '100050', currency: 'UZS' }))).toBe('1 000,5 сум');
    expect(plain(formatMoney({ amount: '100000', currency: 'UZS' }, { alwaysShowFraction: true }))).toBe(
      '1 000,00 сум',
    );
  });

  it('не теряет точность на суммах больше 2^53 минимальных единиц', () => {
    // 2^53 + 1 = 9007199254740993: number в JS превратил бы его в ...992.
    expect(plain(formatMoney({ amount: '9007199254740993', currency: 'UZS' }))).toBe(
      '90 071 992 547 409,93 сум',
    );
  });

  it('работает с валютой без дробной части (0 знаков по ISO 4217)', () => {
    expect(minorUnitDigits('JPY')).toBe(0);
    expect(plain(formatMoney({ amount: '1500', currency: 'JPY' }))).toBe('1 500 JPY');
  });

  it('форматирует отрицательные суммы (возвраты)', () => {
    expect(plain(formatMoney({ amount: '-250000', currency: 'UZS' }))).toBe('-2 500 сум');
  });

  it('отклоняет дробные и мусорные суммы вместо тихой ошибки', () => {
    expect(() => formatMoney({ amount: '12.5', currency: 'UZS' })).toThrow(RangeError);
    expect(() => formatMoney({ amount: '1e6', currency: 'UZS' })).toThrow(RangeError);
    expect(() => formatMoney({ amount: '', currency: 'UZS' })).toThrow(RangeError);
  });
});

describe('toDecimalString', () => {
  it.each([
    ['0', 2, '0.00'],
    ['5', 2, '0.05'],
    ['100', 2, '1.00'],
    ['00100', 2, '1.00'],
    ['-5', 2, '-0.05'],
    ['1500', 0, '1500'],
  ])('%s при %i знаках → %s', (amount, digits, expected) => {
    expect(toDecimalString(amount, digits)).toBe(expected);
  });
});

describe('formatMoneyCompact', () => {
  it('сокращает крупные суммы для тесных мест', () => {
    expect(plain(formatMoneyCompact({ amount: '96000000', currency: 'UZS' }))).toBe('960 тыс. сум');
    expect(plain(formatMoneyCompact({ amount: '120000000', currency: 'UZS' }))).toBe('1,2 млн сум');
  });
});

describe('formatPrice', () => {
  const sums = (value: number) => ({ amount: String(value * 100), currency: 'UZS' });
  const plain = (text: string) => text.replace(/\u00a0/g, ' ');

  it('круглые цены — коротко: млн и тыс.', () => {
    expect(plain(formatPrice(sums(1_200_000)))).toBe('1,2 млн сум');
    expect(plain(formatPrice(sums(1_250_000)))).toBe('1,25 млн сум');
    expect(plain(formatPrice(sums(850_000)))).toBe('850 тыс. сум');
    expect(plain(formatPrice(sums(950)))).toBe('950 сум');
  });

  it('если коротко неточно — полная сумма, чтобы не обманывать', () => {
    expect(plain(formatPrice(sums(1_249_000)))).toBe('1 249 000 сум');
    expect(plain(formatPrice({ amount: '100050', currency: 'UZS' }))).toBe('1 000,5 сум');
  });
});

