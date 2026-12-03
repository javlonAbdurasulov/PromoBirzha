/**
 * Короткие числа и окончания для интерфейса. Все строки — для чтения человеком:
 * «48 тыс.», «31 отзыв», «64 отзыва», «4,8».
 */
const LOCALE = 'ru-RU';

const ratingFormatter = new Intl.NumberFormat(LOCALE, { minimumFractionDigits: 1, maximumFractionDigits: 1 });
const pluralRules = new Intl.PluralRules(LOCALE);

/** 48 000 → «48 тыс.», 1 250 000 → «1,3 млн». fractionDigits = 0: 12 400 → «12 тыс.» */
export function formatCompact(value: number, fractionDigits = 1): string {
  return new Intl.NumberFormat(LOCALE, { notation: 'compact', maximumFractionDigits: fractionDigits }).format(value);
}

/** 4.8 → «4,8». */
export function formatRating(value: number): string {
  return ratingFormatter.format(value);
}

export interface PluralForms {
  /** 1, 21, 31: «отзыв» */
  one: string;
  /** 2–4, 22–24: «отзыва» */
  few: string;
  /** 0, 5–20, 25–30: «отзывов» */
  many: string;
}

/** 31 → «31 отзыв», 64 → «64 отзыва», 5 → «5 отзывов». */
export function plural(count: number, forms: PluralForms): string {
  const category = pluralRules.select(count);
  const word = category === 'one' ? forms.one : category === 'few' ? forms.few : forms.many;
  return `${count} ${word}`;
}
