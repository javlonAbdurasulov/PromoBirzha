import type { ContentLanguageCode } from '@/shared/api/types';

/** Языки контента (ADR 0029): в Узбекистане по ним заказчик понимает, чья это аудитория. */
export const LANGUAGES: readonly { code: ContentLanguageCode; label: string }[] = [
  { code: 'uzbek', label: 'Узбекский' },
  { code: 'russian', label: 'Русский' },
  { code: 'english', label: 'Английский' },
];

export const languageLabel = (code: ContentLanguageCode): string => LANGUAGES.find((l) => l.code === code)?.label ?? code;

/** «на узбекском и русском» — для строки в профиле. */
export function languagesText(codes: readonly ContentLanguageCode[]): string {
  const forms: Record<ContentLanguageCode, string> = { uzbek: 'узбекском', russian: 'русском', english: 'английском' };
  const words = LANGUAGES.filter((l) => codes.includes(l.code)).map((l) => forms[l.code]);
  if (words.length === 0) return '';
  return `на ${words.length === 1 ? words[0] : `${words.slice(0, -1).join(', ')} и ${words[words.length - 1]}`}`;
}

export const isLanguageCode = (value: string | null): value is ContentLanguageCode => LANGUAGES.some((l) => l.code === value);
