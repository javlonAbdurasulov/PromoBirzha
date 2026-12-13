import { audienceLines, draftOf, mainAgeGroup, parseDraft } from './audience';

describe('аудитория площадки', () => {
  it('строки — только то, что указал блогер', () => {
    expect(audienceLines({ femalePercent: 70, ages: [], cities: [] })).toEqual([{ label: 'Пол', value: 'женщины 70 %, мужчины 30 %' }]);
    const full = { femalePercent: 64, ages: [3, 31, 40, 18, 8], cities: [{ name: 'Ташкент', percent: 62 }] };
    expect(audienceLines(full).map((line) => line.label)).toEqual(['Пол', 'Возраст', 'Города']);
    expect(mainAgeGroup(full)).toBe('25–34');
  });

  it('черновик проверяется так же, как на сервере', () => {
    const draft = draftOf(null);
    expect(parseDraft({ ...draft, femalePercent: '101' })).toEqual({ error: 'Доля женщин — число от 0 до 100.' });
    expect(parseDraft({ ...draft, femalePercent: '60', ages: ['10', '', '', '', ''] })).toHaveProperty('error');
    expect(parseDraft({ ...draft, femalePercent: '60', cities: [{ name: 'Ташкент', percent: '70' }, { name: 'ташкент', percent: '10' }] })).toEqual({
      error: 'Города повторяются.',
    });
    expect(parseDraft({ femalePercent: '60', ages: ['5', '30', '40', '20', '5'], cities: [{ name: ' Бухара ', percent: '12' }] })).toEqual({
      audience: { femalePercent: 60, ages: [5, 30, 40, 20, 5], cities: [{ name: 'Бухара', percent: 12 }] },
    });
  });
});
