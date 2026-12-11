import { describeHandleProblem, normalizeHandle } from './handle';

describe('адрес аккаунта', () => {
  it.each([
    ['telegram', 'https://t.me/Tashkent_Food', 'tashkent_food'],
    ['telegram', 'Tashkent_Food', 'tashkent_food'],
    ['telegram', '@tashkent_food', 'tashkent_food'],
    ['telegram', 'https://t.me/s/tashkent_food', 'tashkent_food'],
    ['telegram', '\u200Bt.me/tashkent_food\u200E', 'tashkent_food'],
    ['instagram', 'https://instagram.com/foodie.uz?igsh=MTd3', 'foodie.uz'],
    ['tikTok', 'tiktok.com/@foodie_uz', 'foodie_uz'],
    ['youTube', 'https://www.youtube.com/c/FoodTashkent/videos', 'foodtashkent'],
  ] as const)('%s: «%s» → %s', (platform, input, expected) => {
    expect(normalizeHandle(platform, input)).toBe(expected);
    expect(describeHandleProblem(platform, input)).toBeNull();
  });

  it('без @ — так же, как с @: собачка не обязательна', () => {
    expect(normalizeHandle('instagram', 'dilnoza.eats')).toBe(normalizeHandle('instagram', '@dilnoza.eats'));
  });

  it.each([
    ['telegram', 'https://instagram.com/foodie', 'Это ссылка не на Telegram'],
    ['telegram', 'Tashkent food', 'не бывает пробелов'],
    ['telegram', 'food', 'от 5 до 32'],
    ['youTube', 'https://www.youtube.com/channel/UC1234567890', 'youtube.com/@имя'],
  ] as const)('%s: «%s» — объясняем, что не так', (platform, input, expected) => {
    expect(normalizeHandle(platform, input)).toBeNull();
    expect(describeHandleProblem(platform, input)).toContain(expected);
  });
});
