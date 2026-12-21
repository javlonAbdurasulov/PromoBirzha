import { toNumber } from '@/shared/api/required';
import type { AudienceInfo, AudienceLanguageCode, ChannelAudience, PlatformCode, StatsLevel } from '@/shared/api/types';

/**
 * Возрастные группы — так, как их показывает статистика площадки (ADR 0033): блогер переписывает цифры один в один.
 * У Telegram пола и возраста в статистике нет — там языки подписчиков.
 */
export const AGE_GROUPS: Record<PlatformCode, readonly string[]> = {
  instagram: ['13–17', '18–24', '25–34', '35–44', '45–54', '55–64', '65+'],
  youTube: ['13–17', '18–24', '25–34', '35–44', '45–54', '55–64', '65+'],
  tikTok: ['18–24', '25–34', '35–44', '45–54', '55+'],
  telegram: [],
};

/** Группы ADR 0030 — у аудиторий, сохранённых раньше, если сервер не прислал свои подписи. */
const LEGACY_AGE_GROUPS = ['13–17', '18–24', '25–34', '35–44', '45+'];

export const MAX_CITIES = 3;

/** У Telegram-канала вместо пола, возраста и городов — языки подписчиков. */
export const usesLanguages = (platform: PlatformCode) => platform === 'telegram';

export const LANGUAGES: readonly { code: AudienceLanguageCode; label: string }[] = [
  { code: 'uzbek', label: 'Узбекский' },
  { code: 'russian', label: 'Русский' },
  { code: 'english', label: 'Английский' },
  { code: 'other', label: 'Другие' },
];

const LANGUAGE_LABEL = Object.fromEntries(LANGUAGES.map((l) => [l.code, l.label])) as Record<AudienceLanguageCode, string>;

/** Где в приложении площадки эти цифры — подсказка в форме. */
export const STATS_WHERE: Record<PlatformCode, string> = {
  instagram: 'Instagram: профессиональная панель → Статистика → Подписчики (аудитория).',
  tikTok: 'TikTok: TikTok Studio → Аналитика → Подписчики.',
  youTube: 'YouTube: Творческая студия → Аналитика → Аудитория.',
  telegram: 'Telegram: откройте канал → Статистика → раздел «Языки».',
};

/** Откуда цифры аудитории — одной фразой рядом с ними (docs/blogger-info-principles.md). */
export const AUDIENCE_LEVEL_TEXT: Partial<Record<StatsLevel, string>> = {
  declared: 'со слов блогера',
  screenshots: 'модератор сверил по скриншотам статистики',
};

export const audienceLevelText = (audience: ChannelAudience) => AUDIENCE_LEVEL_TEXT[audience.level] ?? 'со слов блогера';

/** Подписи к долям возраста: что прислал сервер, у старых записей — пять групп ADR 0030. */
export function ageGroupsOf(audience: AudienceInfo): readonly string[] {
  const ages = audience.ages ?? [];
  const groups = audience.ageGroups && audience.ageGroups.length > 0 ? audience.ageGroups : LEGACY_AGE_GROUPS;
  return ages.length === groups.length ? groups : [];
}

export interface Share {
  label: string;
  percent: number;
}

/** Доли возраста с подписями; пусто — возраст не указан. */
export function ageShares(audience: AudienceInfo): Share[] {
  const groups = ageGroupsOf(audience);
  return groups.map((label, index) => ({ label, percent: toNumber(audience.ages?.[index]) ?? 0 }));
}

export function languageShares(audience: AudienceInfo): Share[] {
  return (audience.languages ?? []).map((l) => ({ label: LANGUAGE_LABEL[l.language], percent: toNumber(l.percent) ?? 0 }));
}

export const femaleOf = (audience: AudienceInfo): number | null => toNumber(audience.femalePercent);

export interface AudienceLine {
  label: string;
  value: string;
}

/** «женщины 64 %, мужчины 36 %», «25–34 — 40 %», «Ташкент — 62 %»: только то, что указал блогер, без расчётов сверху. */
export function audienceLines(audience: AudienceInfo): AudienceLine[] {
  const lines: AudienceLine[] = [];
  const languages = languageShares(audience);
  if (languages.length > 0) {
    lines.push({ label: 'Языки подписчиков', value: languages.map((l) => `${l.label.toLowerCase()} ${l.percent} %`).join(', ') });
  }
  const female = femaleOf(audience);
  if (female !== null) lines.push({ label: 'Пол', value: `женщины ${female} %, мужчины ${100 - female} %` });
  const ages = ageShares(audience);
  if (ages.length > 0) lines.push({ label: 'Возраст', value: ages.map((age) => `${age.label} — ${age.percent} %`).join(', ') });
  const cities = audience.cities ?? [];
  if (cities.length > 0) {
    lines.push({ label: 'Города', value: cities.map((city) => `${city.name} — ${toNumber(city.percent) ?? 0} %`).join(', ') });
  }
  return lines;
}

/** Самая большая возрастная группа — для короткой строки: «чаще 25–34». Не расчёт, а выбор из указанного. */
export function mainAgeGroup(audience: AudienceInfo): string | null {
  const ages = ageShares(audience);
  if (ages.length === 0) return null;
  return ages.reduce((top, age) => (age.percent > top.percent ? age : top)).label;
}

export interface AudienceDraft {
  /** Доля женщин; мужчины — 100 минус она. Пусто — пол не указан. */
  female: string;
  ages: string[];
  cities: { name: string; percent: string }[];
  languages: Record<AudienceLanguageCode, string>;
}

const noLanguages = (): Record<AudienceLanguageCode, string> => ({ uzbek: '', russian: '', english: '', other: '' });

export const emptyDraft = (platform: PlatformCode): AudienceDraft => ({
  female: '',
  ages: AGE_GROUPS[platform].map(() => ''),
  cities: [],
  languages: noLanguages(),
});

/** Черновик формы из сохранённого. Возрасты в старых группах (не как у площадки) не переносим — их надо переписать заново. */
export function draftOf(platform: PlatformCode, audience: AudienceInfo | null | undefined): AudienceDraft {
  if (!audience) return emptyDraft(platform);
  const groups = AGE_GROUPS[platform];
  const sameGroups = (audience.ageGroups ?? []).join() === groups.join() && (audience.ages ?? []).length === groups.length;
  const languages = noLanguages();
  for (const l of audience.languages ?? []) languages[l.language] = String(toNumber(l.percent) ?? '');
  const female = femaleOf(audience);
  return {
    female: female === null ? '' : String(female),
    ages: sameGroups ? (audience.ages ?? []).map((age) => String(toNumber(age) ?? '')) : groups.map(() => ''),
    cities: (audience.cities ?? []).map((city) => ({ name: city.name, percent: String(toNumber(city.percent) ?? '') })),
    languages,
  };
}

const percent = (value: string) => (/^\d{1,3}$/.test(value.trim()) ? Number(value.trim()) : null);

/** Сумма заполненных долей — показывается под полями, пока блогер вписывает цифры. */
export const sumOf = (values: readonly string[]) => values.reduce((sum, value) => sum + (percent(value) ?? 0), 0);

/** Черновик → данные для сервера или понятная ошибка. Правила — те же, что на сервере. */
export function parseDraft(platform: PlatformCode, draft: AudienceDraft): { audience: AudienceInfo } | { error: string } {
  if (usesLanguages(platform)) {
    const filled = LANGUAGES.filter((l) => draft.languages[l.code].trim() !== '');
    if (filled.length === 0) return { error: 'Впишите хотя бы один язык из статистики канала.' };
    const languages = [];
    for (const l of filled) {
      const share = percent(draft.languages[l.code]);
      if (share === null || share < 1 || share > 100) return { error: `${l.label}: доля — число от 1 до 100.` };
      languages.push({ language: l.code, percent: share });
    }
    const sum = languages.reduce((a, l) => a + l.percent, 0);
    if (sum < 95 || sum > 105) return { error: `Языки: в сумме должно быть около 100 %, сейчас ${sum} %.` };
    return { audience: { femalePercent: null, ages: [], cities: [], languages } };
  }

  const female = percent(draft.female);
  if (female === null || female > 100) return { error: 'Пол: укажите, сколько процентов женщин или мужчин, — от 0 до 100.' };

  const groups = AGE_GROUPS[platform];
  const filled = draft.ages.filter((age) => age.trim() !== '');
  let ages: number[] = [];
  if (filled.length > 0) {
    const parsed = draft.ages.map(percent);
    if (parsed.some((age) => age === null || age > 100)) {
      return { error: `Возраст: заполните все ${groups.length} групп числами от 0 до 100 или оставьте все пустыми.` };
    }
    ages = parsed as number[];
    const sum = ages.reduce((a, b) => a + b, 0);
    if (sum < 95 || sum > 105) return { error: `Возраст: в сумме должно быть около 100 %, сейчас ${sum} %.` };
  }

  const cities = draft.cities.filter((city) => city.name.trim() !== '' || city.percent.trim() !== '');
  if (cities.length > MAX_CITIES) return { error: `Не больше ${MAX_CITIES} городов.` };
  const parsedCities = [];
  for (const city of cities) {
    const name = city.name.trim();
    const share = percent(city.percent);
    if (name.length < 2 || name.length > 60) return { error: 'Название города — от 2 до 60 символов.' };
    if (share === null || share < 1 || share > 100) return { error: `${name}: доля — число от 1 до 100.` };
    parsedCities.push({ name, percent: share });
  }
  if (new Set(parsedCities.map((city) => city.name.toLowerCase())).size !== parsedCities.length) return { error: 'Города повторяются.' };
  if (parsedCities.reduce((a, c) => a + c.percent, 0) > 100) return { error: 'Города в сумме — не больше 100 %.' };

  return { audience: { femalePercent: female, ages, cities: parsedCities } };
}
