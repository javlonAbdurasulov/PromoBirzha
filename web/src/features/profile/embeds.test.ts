import { appLink, embedOf, instagramRatio, reportedHeight, youTubeCover } from './embeds';

const REEL = 'https://www.instagram.com/reel/DhIWvC7o9eh/?igsh=abc';
const ANDROID = 'Mozilla/5.0 (Linux; Android 15; Pixel 9) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Mobile Safari/537.36';

describe('окно площадки по ссылке', () => {
  it.each([
    [REEL, 'https://www.instagram.com/reel/DhIWvC7o9eh/embed/', 'instagram'],
    ['https://instagram.com/reels/DhIWvC7o9eh', 'https://www.instagram.com/reel/DhIWvC7o9eh/embed/', 'instagram'],
    ['https://www.instagram.com/dilnoza.eats/p/DhIWvC7o9eh/', 'https://www.instagram.com/p/DhIWvC7o9eh/embed/', 'instagram'],
    ['https://www.tiktok.com/@user/video/6718335390845095173?lang=ru', 'https://www.tiktok.com/player/v1/6718335390845095173?', 'vertical'],
    ['https://www.youtube.com/shorts/dQw4w9WgXcQ', 'https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?', 'vertical'],
    ['https://youtu.be/dQw4w9WgXcQ', 'https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?', 'wide'],
    ['https://t.me/dilnoza_eats/1520', 'https://t.me/dilnoza_eats/1520?embed=1&dark=1', 'telegram'],
  ])('%s', (url, src, shape) => {
    const embed = embedOf(url);
    expect(embed?.src.startsWith(src)).toBe(true);
    expect(embed?.shape).toBe(shape);
  });

  it.each(['https://vm.tiktok.com/ZMabc/', 'https://www.instagram.com/dilnoza.eats/', 'https://t.me/dilnoza_eats', 'https://instagram.com.evil.uz/reel/DhIWvC7o9eh/', 'не ссылка'])(
    'не встраиваем: %s',
    (url) => expect(embedOf(url)).toBeNull(),
  );
});

it('низ окна Instagram не виден, а видео не обрезано', () => {
  // Замер настоящего окна 26.12: ширина 360 — высота 658, из них видео 450.
  expect(instagramRatio(360, 658)).toBe(1.25);
  // Автор скрыл лайки — окно ниже, но видео того же размера.
  expect(instagramRatio(360, 634)).toBe(1.25);
  // Горизонтальное видео.
  expect(instagramRatio(360, 54 + 202.5 + 154)).toBeCloseTo(9 / 16);
  // Окно ещё не разложилось.
  expect(instagramRatio(0, 658)).toBe(1.25);
  expect(instagramRatio(360, 100)).toBe(1.25);
});

it('обложка YouTube берётся по ссылке', () => {
  expect(youTubeCover('https://youtu.be/dQw4w9WgXcQ')?.src).toBe('https://i.ytimg.com/vi/dQw4w9WgXcQ/hq720.jpg');
  expect(youTubeCover(REEL)).toBeNull();
});

it('высоту берём только из сообщений о размере', () => {
  expect(reportedHeight('{"type":"MEASURE","details":{"height":658}}')).toBe(658);
  expect(reportedHeight('{"event":"resize","height":502}')).toBe(502);
  expect(reportedHeight('{"type":"MOUNTED","details":{}}')).toBeNull();
  expect(reportedHeight('мусор')).toBeNull();
  expect(reportedHeight(null)).toBeNull();
});

it('на андроиде кнопка просит приложение Instagram, иначе — обычная ссылка', () => {
  const android = appLink(REEL, 'instagram', ANDROID);
  expect(android.href).toContain('package=com.instagram.android');
  expect(android.href).toContain(encodeURIComponent(REEL));
  expect(android.newTab).toBe(false);
  expect(appLink(REEL, 'instagram', 'Mozilla/5.0 (iPhone; CPU iPhone OS 19_0 like Mac OS X)').href).toBe(REEL);
  expect(appLink('https://t.me/a_channel/1', 'telegram', ANDROID).href).toBe('https://t.me/a_channel/1');
});
