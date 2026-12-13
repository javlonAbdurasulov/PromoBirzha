// Нагрузочный сценарий k6 для того, что видит гость (ADR 0028): главная, каталог с фильтрами и листанием, профиль.
// Запуск (API на :5080, демо-данные включены):
//   k6 run tests/load/catalog.js
//   k6 run -e BASE_URL=https://staging.example.uz -e VUS=50 -e DURATION=3m tests/load/catalog.js
// Пороги — цель для прода: 95% ответов быстрее 300 мс, ошибок меньше 1%.
// 429 (лимит запросов с одного адреса) — ожидаемо при большой нагрузке с одной машины: для честного теста
// поднимите RateLimits:Catalog в окружении стенда.
import http from 'k6/http';
import { check, sleep } from 'k6';

const BASE = __ENV.BASE_URL || 'http://localhost:5080';

export const options = {
  vus: Number(__ENV.VUS || 20),
  duration: __ENV.DURATION || '1m',
  thresholds: {
    http_req_failed: ['rate<0.01'],
    'http_req_duration{kind:catalog}': ['p(95)<300'],
    'http_req_duration{kind:profile}': ['p(95)<300'],
    'http_req_duration{kind:home}': ['p(95)<200'],
  },
};

const PLATFORMS = ['telegram', 'instagram', 'tikTok', 'youTube'];
const TOPICS = ['food', 'beauty', 'tech', 'auto', 'travel', 'family', ''];
const SORTS = ['recommended', 'priceAsc', 'viewsDesc'];
const PAGE_SIZES = [5, 10, 15, 20];

const pick = (list) => list[Math.floor(Math.random() * list.length)];
// Как браузер: сжатие и «304, не менялось» по ETag.
const headers = { 'Accept-Encoding': 'br, gzip' };

export default function () {
  const home = http.get(`${BASE}/api/stats/home`, { headers, tags: { kind: 'home' } });
  check(home, { 'главная: 200': (r) => r.status === 200 });

  const query = [
    `platform=${pick(PLATFORMS)}`,
    `sort=${pick(SORTS)}`,
    `pageSize=${pick(PAGE_SIZES)}`,
    ...(Math.random() < 0.5 ? [`topic=${pick(TOPICS)}`] : []),
  ]
    .filter((part) => !part.endsWith('='))
    .join('&');
  const page = http.get(`${BASE}/api/catalog/bloggers?${query}`, { headers, tags: { kind: 'catalog' } });
  check(page, { 'каталог: 200': (r) => r.status === 200 || r.status === 400 });

  // Повтор той же страницы с ETag — должен прийти 304 без тела.
  const etag = page.headers['Etag'];
  if (etag) {
    const again = http.get(`${BASE}/api/catalog/bloggers?${query}`, { headers: { ...headers, 'If-None-Match': etag }, tags: { kind: 'catalog' } });
    check(again, { 'каталог повторно: 304': (r) => r.status === 304 });
  }

  const items = page.status === 200 ? page.json('items') : [];
  if (items && items.length > 0) {
    const id = pick(items).profileId;
    const profile = http.get(`${BASE}/api/bloggers/${id}`, { headers, tags: { kind: 'profile' } });
    check(profile, { 'профиль: 200': (r) => r.status === 200 });
  }

  sleep(1 + Math.random() * 2);
}
