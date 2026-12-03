/**
 * Деньги по общему контракту: {"amount":"100000","currency":"UZS"}.
 * amount — строка с целым числом минимальных единиц (тийинов). Строка, потому что
 * int64 больше 2^53 не помещается в number JavaScript без потери точности.
 *
 * Клиент деньги только показывает. Сложение, комиссии и итоги считает сервер.
 */
export interface Money {
  amount: string;
  currency: string;
}

const CURRENCY_LABELS: Record<string, string> = {
  UZS: 'сум',
};

const INTEGER_PATTERN = /^-?\d+$/;
const NO_BREAK_SPACE = String.fromCharCode(0x00a0);

/** Число знаков после запятой по ISO 4217 (UZS — 2). Берём из Intl, а не хардкодим. */
export function minorUnitDigits(currency: string): number {
  const digits = new Intl.NumberFormat('en', { style: 'currency', currency }).resolvedOptions()
    .maximumFractionDigits;
  return digits ?? 2;
}

/** Переводит минимальные единицы в точную десятичную строку без float: "100050" → "1000.50". */
export function toDecimalString(amount: string, digits: number): string {
  if (!INTEGER_PATTERN.test(amount)) {
    throw new RangeError(`Сумма должна быть целым числом минимальных единиц, получено «${amount}».`);
  }

  const negative = amount.startsWith('-');
  const value = (negative ? amount.slice(1) : amount).replace(/^0+(?=\d)/, '');
  if (digits === 0) {
    return (negative ? '-' : '') + value;
  }

  const padded = value.padStart(digits + 1, '0');
  const integerPart = padded.slice(0, -digits);
  const fractionPart = padded.slice(-digits);
  return `${negative ? '-' : ''}${integerPart}.${fractionPart}`;
}

export interface FormatMoneyOptions {
  locale?: string;
  /** Показывать дробную часть, даже если она нулевая. По умолчанию — нет: «1 000 сум». */
  alwaysShowFraction?: boolean;
}

export function formatMoney(money: Money, options: FormatMoneyOptions = {}): string {
  const { locale = 'ru-RU', alwaysShowFraction = false } = options;
  const digits = minorUnitDigits(money.currency);
  const decimal = toDecimalString(money.amount, digits);

  const formatter = new Intl.NumberFormat(locale, {
    style: 'decimal',
    minimumFractionDigits: alwaysShowFraction ? digits : 0,
    maximumFractionDigits: digits,
  });

  // Intl принимает десятичную строку и форматирует её точно (без перевода в float).
  const formatted = formatter.format(decimal as unknown as number);
  const label = CURRENCY_LABELS[money.currency] ?? money.currency;
  return `${formatted}${NO_BREAK_SPACE}${label}`;
}

/**
 * Коротко, для тесных мест вроде клетки календаря: «960 тыс. сум».
 * Только для показа: округление допустимо, в расчётах не используется.
 */
export function formatMoneyCompact(money: Money, locale = 'ru-RU'): string {
  const digits = minorUnitDigits(money.currency);
  const major = Number(BigInt(toDecimalString(money.amount, 0)) / 10n ** BigInt(digits));
  const formatted = new Intl.NumberFormat(locale, { notation: 'compact', maximumFractionDigits: 1 }).format(major);
  const label = CURRENCY_LABELS[money.currency] ?? money.currency;
  return `${formatted}${NO_BREAK_SPACE}${label}`;
}
