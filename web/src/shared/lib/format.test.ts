import { compactWord, formatCompact, formatRating, plural } from './format';

const plain = (text: string) => text.replace(/\s/g, ' ');
const REVIEWS = { one: 'отзыв', few: 'отзыва', many: 'отзывов' };

describe('formatCompact', () => {
  it.each([
    [48000, '48 тыс.'],
    [12400, '12,4 тыс.'],
    [1250000, '1,3 млн'],
    [950, '950'],
  ])('%i → %s', (value, expected) => {
    expect(plain(formatCompact(value))).toBe(expected);
  });

  it('без дробной части для «≈ 12 тыс. просмотров»', () => {
    expect(plain(formatCompact(12400, 0))).toBe('12 тыс.');
  });
});

describe('compactWord', () => {
  const VIEWS = { one: 'просмотр', few: 'просмотра', many: 'просмотров' };
  it.each([
    [19181, 'просмотров'],
    [1002, 'просмотров'],
    [1_000_001, 'просмотров'],
    [21, 'просмотр'],
    [952, 'просмотра'],
  ])('%i → %s', (count, expected) => {
    expect(compactWord(count, VIEWS)).toBe(expected);
  });
});

describe('formatRating', () => {
  it('всегда один знак после запятой', () => {
    expect(formatRating(4.8)).toBe('4,8');
    expect(formatRating(5)).toBe('5,0');
  });
});

describe('plural', () => {
  it.each([
    [1, '1 отзыв'],
    [21, '21 отзыв'],
    [31, '31 отзыв'],
    [2, '2 отзыва'],
    [64, '64 отзыва'],
    [0, '0 отзывов'],
    [5, '5 отзывов'],
    [11, '11 отзывов'],
    [12, '12 отзывов'],
  ])('%i → %s', (count, expected) => {
    expect(plural(count, REVIEWS)).toBe(expected);
  });
});
