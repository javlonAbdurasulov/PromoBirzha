import { ageShares, audienceLines, draftOf, emptyDraft, mainAgeGroup, parseDraft, sumOf } from './audience';

const INSTAGRAM_GROUPS = ['13–17', '18–24', '25–34', '35–44', '45–54', '55–64', '65+'];

describe('аудитория площадки', () => {
  it('строки — только то, что указал блогер', () => {
    expect(audienceLines({ femalePercent: 70, ages: [], cities: [] })).toEqual([{ label: 'Пол', value: 'женщины 70 %, мужчины 30 %' }]);
    const full = { femalePercent: 64, ages: [2, 29, 40, 18, 7, 3, 1], ageGroups: INSTAGRAM_GROUPS, cities: [{ name: 'Ташкент', percent: 62 }] };
    expect(audienceLines(full).map((line) => line.label)).toEqual(['Пол', 'Возраст', 'Города']);
    expect(mainAgeGroup(full)).toBe('25–34');
    expect(ageShares(full).at(-1)).toEqual({ label: '65+', percent: 1 });
  });

  it('старая запись без подписей групп — пять групп, как сохраняли раньше', () => {
    expect(ageShares({ femalePercent: 50, ages: [3, 31, 40, 18, 8], cities: [] }).map((age) => age.label)).toEqual(['13–17', '18–24', '25–34', '35–44', '45+']);
  });

  it('Telegram — языки подписчиков вместо пола', () => {
    const telegram = { femalePercent: null, ages: [], cities: [], languages: [{ language: 'uzbek' as const, percent: 58 }, { language: 'russian' as const, percent: 42 }] };
    expect(audienceLines(telegram)).toEqual([{ label: 'Языки подписчиков', value: 'узбекский 58 %, русский 42 %' }]);
  });

  it('черновик Instagram проверяется так же, как на сервере: семь групп возраста', () => {
    const draft = emptyDraft('instagram');
    expect(draft.ages).toHaveLength(7);
    expect(parseDraft('instagram', { ...draft, female: '101' })).toHaveProperty('error');
    expect(parseDraft('instagram', { ...draft, female: '60', ages: ['10', '', '', '', '', '', ''] })).toHaveProperty('error');
    expect(parseDraft('instagram', { ...draft, female: '60', cities: [{ name: 'Ташкент', percent: '70' }, { name: 'ташкент', percent: '10' }] })).toEqual({
      error: 'Города повторяются.',
    });
    expect(parseDraft('instagram', { ...draft, female: '35', ages: ['2', '30', '40', '18', '6', '3', '1'], cities: [{ name: ' Бухара ', percent: '12' }] })).toEqual({
      audience: { femalePercent: 35, ages: [2, 30, 40, 18, 6, 3, 1], cities: [{ name: 'Бухара', percent: 12 }] },
    });
  });

  it('черновик TikTok — пять групп с 18 лет; старые возрасты в форму не переносятся', () => {
    expect(emptyDraft('tikTok').ages).toHaveLength(5);
    const legacy = draftOf('tikTok', { femalePercent: 40, ages: [3, 31, 40, 18, 8], cities: [] });
    expect(legacy.female).toBe('40');
    expect(legacy.ages).toEqual(['', '', '', '', '']);
  });

  it('черновик Telegram — только языки, в сумме около 100 %', () => {
    const draft = emptyDraft('telegram');
    expect(parseDraft('telegram', draft)).toEqual({ error: 'Впишите хотя бы один язык из статистики канала.' });
    expect(parseDraft('telegram', { ...draft, languages: { ...draft.languages, uzbek: '50', russian: '20' } })).toEqual({
      error: 'Языки: в сумме должно быть около 100 %, сейчас 70 %.',
    });
    expect(parseDraft('telegram', { ...draft, languages: { ...draft.languages, uzbek: '58', russian: '42' } })).toEqual({
      audience: { femalePercent: null, ages: [], cities: [], languages: [{ language: 'uzbek', percent: 58 }, { language: 'russian', percent: 42 }] },
    });
    expect(sumOf(['58', '', '40'])).toBe(98);
  });
});
