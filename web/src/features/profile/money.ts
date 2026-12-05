import { minorUnitDigits } from '@/shared/money/formatMoney';

const MAX_DIGITS = 13;

/**
 * Сумма, которую человек ввёл в сумах («1 200 000»), — в минимальные единицы строкой («120000000»).
 * Только целые суммы: тийины в рекламе не встречаются. Через BigInt — без потерь точности.
 */
export function sumsToMinor(input: string, currency = 'UZS'): string | null {
  const clean = input.replace(/[\s\u00a0]/g, '');
  if (!/^\d+$/.test(clean) || clean.length > MAX_DIGITS) return null;
  const value = BigInt(clean);
  if (value <= 0n) return null;
  return (value * 10n ** BigInt(minorUnitDigits(currency))).toString();
}

/** Обратно — для поля ввода: «120000000» → «1200000». Дробная часть (если вдруг есть) отбрасывается. */
export function minorToSums(amount: string, currency = 'UZS'): string {
  if (!/^\d+$/.test(amount)) return '';
  return (BigInt(amount) / 10n ** BigInt(minorUnitDigits(currency))).toString();
}

/** Разряды пробелами по мере ввода: «1200000» → «1 200 000». */
export function groupDigits(value: string): string {
  const digits = value.replace(/\D/g, '');
  return digits.replace(/\B(?=(\d{3})+(?!\d))/g, ' ');
}
