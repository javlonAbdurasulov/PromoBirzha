import { toNumber } from '@/shared/api/required';
import type { AudienceInfo, ChannelAudience, StatsLevel } from '@/shared/api/types';

/** Возрастные группы — как в статистике площадок и в том же порядке, что и на сервере (ADR 0030). */
export const AGE_GROUPS = ['13–17', '18–24', '25–34', '35–44', '45+'] as const;
export const MAX_CITIES = 3;

/** Откуда цифры аудитории — одной фразой рядом с ними (docs/blogger-info-principles.md). */
export const AUDIENCE_LEVEL_TEXT: Partial<Record<StatsLevel, string>> = {
  declared: 'со слов блогера',
  screenshots: 'модератор сверил по скриншотам статистики',
};

export const audienceLevelText = (audience: ChannelAudience) => AUDIENCE_LEVEL_TEXT[audience.level] ?? 'со слов блогера';

export interface AudienceLine {
  label: string;
  value: string;
}

/** «Женщины 64 %, мужчины 36 %», «25–34 — 40 %», «Ташкент — 62 %»: только то, что указал блогер, без расчётов сверху. */
export function audienceLines(audience: AudienceInfo): AudienceLine[] {
  const female = toNumber(audience.femalePercent) ?? 0;
  const lines: AudienceLine[] = [{ label: 'Пол', value: `женщины ${female} %, мужчины ${100 - female} %` }];
  const ages = (audience.ages ?? []).map((age) => toNumber(age) ?? 0);
  if (ages.length === AGE_GROUPS.length) {
    lines.push({ label: 'Возраст', value: AGE_GROUPS.map((group, index) => `${group} — ${ages[index]} %`).join(', ') });
  }
  const cities = audience.cities ?? [];
  if (cities.length > 0) {
    lines.push({ label: 'Города', value: cities.map((city) => `${city.name} — ${toNumber(city.percent) ?? 0} %`).join(', ') });
  }
  return lines;
}

/** Самая большая возрастная группа — для короткой строки: «чаще 25–34». Не расчёт, а выбор из указанного. */
export function mainAgeGroup(audience: AudienceInfo): string | null {
  const ages = (audience.ages ?? []).map((age) => toNumber(age) ?? 0);
  if (ages.length !== AGE_GROUPS.length) return null;
  const top = ages.indexOf(Math.max(...ages));
  return AGE_GROUPS[top] ?? null;
}

export interface AudienceDraft {
  femalePercent: string;
  ages: string[];
  cities: { name: string; percent: string }[];
}

export const emptyDraft = (): AudienceDraft => ({ femalePercent: '', ages: AGE_GROUPS.map(() => ''), cities: [] });

export function draftOf(audience: AudienceInfo | null | undefined): AudienceDraft {
  if (!audience) return emptyDraft();
  const ages = (audience.ages ?? []).map((age) => String(toNumber(age) ?? ''));
  return {
    femalePercent: String(toNumber(audience.femalePercent) ?? ''),
    ages: ages.length === AGE_GROUPS.length ? ages : AGE_GROUPS.map(() => ''),
    cities: (audience.cities ?? []).map((city) => ({ name: city.name, percent: String(toNumber(city.percent) ?? '') })),
  };
}

const percent = (value: string) => (/^\d{1,3}$/.test(value.trim()) ? Number(value.trim()) : null);

/** Черновик → данные для сервера или понятная ошибка. Правила — те же, что на сервере. */
export function parseDraft(draft: AudienceDraft): { audience: AudienceInfo } | { error: string } {
  const female = percent(draft.femalePercent);
  if (female === null || female > 100) return { error: 'Доля женщин — число от 0 до 100.' };

  const filled = draft.ages.filter((age) => age.trim() !== '');
  let ages: number[] = [];
  if (filled.length > 0) {
    const parsed = draft.ages.map(percent);
    if (parsed.some((age) => age === null || age > 100)) return { error: 'Возраст: заполните все пять групп числами от 0 до 100 или оставьте все пустыми.' };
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
