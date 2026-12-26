import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';
import { caller, json, problem, str, unauthorized } from './auth';
import { attachFiles, attachmentOf, contentUrl, resetFileMocks, seedReadyFile } from './files';
import { latestFor, reviewsPage, trustFor } from './trust';
import { AGE_GROUPS } from '@/features/profile/audience';
import { compressDays, expandRanges } from '@/features/profile/calendar';
import { describeHandleProblem, normalizeHandle } from '@/features/profile/handle';

/**
 * Заглушки профилей: рынок, кабинет блогера и компании, публичный профиль, очередь модерации.
 * Состояние в памяти; resetProfileMocks() — между тестами.
 * Для ручной проверки: публичный профиль /bloggers/0190f7a4-1111-7000-8000-000000000001,
 * в очереди модерации — одна заявка.
 */
type S = components['schemas'];
type OwnProfile = S['OwnBloggerProfileResponse'];
type OwnChannel = S['OwnChannelResponse'];
type Company = S['CompanyProfileResponse'];
type Platform = S['PlatformCode'];

/** Компания из демо-заказов: у company@example.com в заглушках своя анкета, а в заказах — эта. */
export const DEMO_COMPANY_ID = '0190f7a4-6666-7000-8000-000000000001';
const demoCompany: Company = {
  id: DEMO_COMPANY_ID,
  name: 'Kofe Lab',
  industry: 'Кофейни',
  website: 'https://kofelab.example/',
  city: 'Ташкент',
  about: 'Три кофейни в центре Ташкента, обжариваем зерно сами. Ищем блогеров о еде и городе: рассказываем про сезонное меню и новые точки.',
  typicalBudget: { amount: '150000000', currency: 'UZS' },
  phone: '+998901234567',
  version: 1,
  logoUrl: null,
};

/** Что видят блогеры: без телефона и реквизитов. */
function toPublicCompany(company: Company): S['PublicCompanyProfileResponse'] {
  return {
    id: company.id,
    name: company.name,
    industry: company.industry,
    website: company.website,
    city: company.city,
    about: company.about,
    typicalBudget: company.typicalBudget,
    logoUrl: company.logoUrl ?? null,
    onPlatformSince: '2026-12-01T09:00:00Z',
    trust: trustFor(company.id),
    latestReviews: latestFor(company.id),
  };
}

/** Анкета вошедшей компании; в заглушках без анкеты — null. */
export const ownCompanyOf = (userId: string) => companies.get(userId) ?? null;
export const ownBloggerOf = (userId: string) => own.get(userId) ?? null;

const findCompany = (id: unknown) => [demoCompany, ...companies.values()].find((c) => c.id === id);

export const DEMO_BLOGGER_ID = '0190f7a4-1111-7000-8000-000000000001';

const FORMATS: Record<Platform, S['AdFormatCode'][]> = {
  instagram: ['post', 'story', 'video'],
  tikTok: ['video'],
  youTube: ['video'],
  telegram: ['post'],
};
const NAMES: Record<Platform, string> = { instagram: 'Instagram', tikTok: 'TikTok', youTube: 'YouTube', telegram: 'Telegram' };
const URLS: Record<Platform, (h: string) => string> = {
  instagram: (h) => `https://instagram.com/${h}`,
  tikTok: (h) => `https://www.tiktok.com/@${h}`,
  youTube: (h) => `https://www.youtube.com/@${h}`,
  telegram: (h) => `https://t.me/${h}`,
};

const market: S['MarketResponse'] = {
  code: 'UZ',
  currency: 'UZS',
  platforms: (['telegram', 'instagram', 'tikTok', 'youTube'] as const).map((code) => ({
    code,
    name: NAMES[code],
    adsAllowed: true,
    formats: FORMATS[code],
  })),
};

const iso = (date: Date) => date.toISOString().slice(0, 10);
const inDays = (days: number) => iso(new Date(Date.now() + days * 86_400_000));

let counter = 0;
const newId = () => `0190f7a4-2222-7000-8000-${String(++counter).padStart(12, '0')}`;
const newCode = () => `PB-K7M2P${counter % 10}`;

function demoProfile(): OwnProfile {
  return {
    id: DEMO_BLOGGER_ID,
    displayName: 'Дилноза Каримова',
    niche: 'Еда и рестораны',
    topics: ['food', 'lifestyle'],
    city: 'Ташкент',
    about: 'Пишу про кафе и уличную еду Ташкента. Аудитория — 20–35 лет, в основном Ташкент и Самарканд.',
    languages: ['uzbek', 'russian'],
    story: {
      audience: 'Девушки и парни 20–35 лет, в основном Ташкент и Самарканд.',
      brands: 'Evos, Safia, Korzinka',
      notAdvertising: 'Ставки, алкоголь, кредиты',
      workStyle: null,
    },
    hasVerifiedChannel: true,
    version: 7,
    primaryChannelChosen: false,
    // Дни, когда свободна хоть одна площадка: Telegram 2–4 и 9, Instagram 3–6 (ADR 0033).
    availability: [
      { from: inDays(2), to: inDays(6) },
      { from: inDays(9), to: inDays(9) },
    ],
    channels: [
      {
        id: newId(),
        platform: 'telegram',
        availability: [
          { from: inDays(2), to: inDays(4) },
          { from: inDays(9), to: inDays(9) },
        ],
        handle: 'dilnoza_eats',
        url: URLS.telegram('dilnoza_eats'),
        adsAllowed: true,
        stats: {
          subscribers: 48200,
          averageViews: 12400,
          statsPeriodDays: 30,
          statsPostsCount: 22,
          statsUpdatedAt: new Date().toISOString(),
          statsLevel: 'screenshots',
        },
        ownership: { status: 'verified', code: 'PB-H4W2JV', requestedAt: null, rejectReason: null },
        prices: [
          {
            format: 'post',
            price: { amount: '120000000', currency: 'UZS' },
            pinHours: 24,
            keepDays: 7,
            note: null,
            dailyLimit: 1,
          },
        ],
        // Telegram показывает только языки подписчиков (ADR 0033); сверено по скриншотам.
        audience: {
          audience: {
            femalePercent: null,
            ages: [],
            cities: [],
            languages: [
              { language: 'uzbek', percent: 58 },
              { language: 'russian', percent: 38 },
              { language: 'other', percent: 4 },
            ],
            ageGroups: [],
          },
          level: 'screenshots',
          updatedAt: new Date().toISOString(),
        },
      },
      {
        id: newId(),
        platform: 'instagram',
        handle: 'dilnoza.eats',
        url: URLS.instagram('dilnoza.eats'),
        adsAllowed: true,
        availability: [{ from: inDays(3), to: inDays(6) }],
        // Пол, возраст группами Instagram и города — как в его статистике; сверено по скриншотам.
        audience: {
          audience: {
            femalePercent: 64,
            ages: [2, 29, 40, 18, 7, 3, 1],
            ageGroups: ['13–17', '18–24', '25–34', '35–44', '45–54', '55–64', '65+'],
            cities: [
              { name: 'Ташкент', percent: 62 },
              { name: 'Самарканд', percent: 9 },
            ],
          },
          level: 'screenshots',
          updatedAt: new Date().toISOString(),
        },
        stats: {
          subscribers: 31500,
          averageViews: 9800,
          statsPeriodDays: 30,
          statsPostsCount: 14,
          statsUpdatedAt: new Date(Date.now() - 45 * 24 * 60 * 60 * 1000).toISOString(), // старые цифры: видна пометка «давно не обновлялось»
          statsLevel: 'declared',
        },
        ownership: { status: 'pending', code: 'PB-X7B3ND', requestedAt: new Date().toISOString(), rejectReason: null },
        prices: [
          { format: 'story', price: { amount: '60000000', currency: 'UZS' }, pinHours: null, keepDays: null, note: null, dailyLimit: 3 },
          {
            format: 'video',
            price: { amount: '250000000', currency: 'UZS' },
            pinHours: null,
            keepDays: 30,
            note: null,
            dailyLimit: 1,
            // Часть цены — наличными (ADR 0021): через сайт 1 500 000, наличными 1 000 000.
            cash: { amount: '100000000', currency: 'UZS' },
            online: { amount: '150000000', currency: 'UZS' },
          },
        ],
      },
    ],
  };
}

/** Заявки на проверку охватов: id → заявка и где лежит площадка. */
interface ReviewEntry {
  review: S['StatsReviewResponse'];
  profileId: string;
}

/** Демо-заявка в очереди модератора: Дилноза прислала скриншоты Telegram с новыми цифрами. */
function demoReview(profile: OwnProfile): ReviewEntry {
  const channel = profile.channels[0] as OwnChannel;
  const files = [
    seedReadyFile('0190f7a4-0000-7000-8000-000000000001', 'statsProof', 'статистика-30-дней.png', 'image/png'),
    seedReadyFile('0190f7a4-0000-7000-8000-000000000001', 'statsProof', 'охваты-постов.jpg', 'image/jpeg'),
  ];
  return {
    profileId: profile.id,
    review: {
      id: '0190f7a4-7777-7000-8000-000000000001',
      channelId: channel.id,
      status: 'pending',
      subscribers: 49100,
      averageViews: 13100,
      statsPeriodDays: 30,
      statsPostsCount: 24,
      note: 'На втором скриншоте — охваты каждого поста за месяц.',
      files: files.map((id) => attachmentOf(id)).filter((file) => file !== null),
      createdAt: new Date(Date.now() - 3 * 3_600_000).toISOString(),
      reviewedAt: null,
      rejectReason: null,
    },
  };
}

let own = new Map<string, OwnProfile>();
let companies = new Map<string, Company>();
let demo = demoProfile();
let reviews = new Map<string, ReviewEntry>();

function seedReviews() {
  const entry = demoReview(demo);
  reviews = new Map([[entry.review.id, entry]]);
}
seedReviews();

export function resetProfileMocks(): void {
  counter = 0;
  own = new Map();
  companies = new Map();
  resetFileMocks();
  demo = demoProfile();
  portfolios = demoPortfolios();
  seedReviews();
}

/** Для тестов: у блогера уже есть профиль (по умолчанию — пустой, без площадок). */
export function mockOwnProfile(userId: string, patch: Partial<OwnProfile> = {}): OwnProfile {
  const profile: OwnProfile = {
    id: '0190f7a4-3333-7000-8000-000000000001',
    displayName: 'Азиз Рахимов',
    niche: 'IT и гаджеты',
    topics: ['tech'],
    city: null,
    about: null,
    hasVerifiedChannel: false,
    version: 1,
    availability: [],
    channels: [],
    primaryChannelChosen: false,
    ...patch,
  };
  own.set(userId, profile);
  return profile;
}

/** Для тестов и демо: у блогера есть подтверждённый Telegram со свободными днями — можно откликаться на задания. */
export function mockVerifiedBlogger(userId: string, patch: Partial<OwnChannel> = {}): OwnProfile {
  const source = demo.channels.find((c) => c.platform === 'telegram') as OwnChannel;
  const channel: OwnChannel = {
    ...source,
    id: newId(),
    handle: 'aziz_tech',
    url: URLS.telegram('aziz_tech'),
    ownership: { ...source.ownership, status: 'verified', rejectReason: null },
    ...patch,
  };
  return mockOwnProfile(userId, { channels: [channel], availability: channel.availability ?? [], hasVerifiedChannel: channel.ownership.status === 'verified' });
}

const conflict = () => problem(409, 'profile.version_conflict', 'Профиль изменился в другой вкладке. Обновите страницу.');
const notFound = () => problem(404, 'profile.not_found', 'Профиль не найден.');
const bump = (profile: OwnProfile) => ({ ...profile, version: Number(profile.version) + 1 });

const withRole = (request: Request, role: 'blogger' | 'company') => {
  const who = caller(request);
  if (!who) return { error: unauthorized() } as const;
  if (who.user.me.role !== role) return { error: new HttpResponse(null, { status: 403 }) } as const;
  return { userId: who.user.me.id } as const;
};

function channelFrom(body: Record<string, unknown>, previous?: OwnChannel): OwnChannel | Response {
  const platform = (previous?.platform ?? body['platform']) as Platform;
  // Тот же разбор адреса, что на сервере: заглушка не должна принимать то, что сервер отклонит, и наоборот.
  const handle = normalizeHandle(platform, str(body['handle']));
  if (!handle) {
    return problem(400, 'validation.failed', 'Проверьте поля формы.', {
      handle: [describeHandleProblem(platform, str(body['handle'])) ?? 'Проверьте адрес аккаунта.'],
    });
  }
  const views = body['averageViews'] == null ? null : Number(body['averageViews']);
  const sameHandle = previous?.handle === handle;
  return {
    id: previous?.id ?? newId(),
    platform,
    handle,
    url: URLS[platform](handle),
    adsAllowed: true,
    stats: {
      subscribers: Number(body['subscribers']),
      averageViews: views,
      statsPeriodDays: views === null ? null : Number(body['statsPeriodDays']),
      statsPostsCount: views === null ? null : Number(body['statsPostsCount']),
      statsUpdatedAt: new Date().toISOString(),
      statsLevel: 'declared',
    },
    ownership: sameHandle && previous ? previous.ownership : { status: 'unverified', code: newCode(), requestedAt: null, rejectReason: null },
    prices: previous?.prices ?? [],
    // Новая площадка — без свободных дат: их отмечают или копируют с другой площадки (ADR 0033).
    availability: previous?.availability ?? [],
  };
}

const replaceChannel = (userId: string, channel: OwnChannel) => {
  const profile = own.get(userId);
  if (!profile) return;
  const exists = profile.channels.some((c) => c.id === channel.id);
  own.set(
    userId,
    bump({
      ...profile,
      channels: exists ? profile.channels.map((c) => (c.id === channel.id ? channel : c)) : [...profile.channels, channel],
    }),
  );
};

const findChannel = (userId: string, channelId: string) => own.get(userId)?.channels.find((c) => c.id === channelId);

const toPublic = (profile: OwnProfile): S['PublicBloggerProfileResponse'] => ({
  id: profile.id,
  displayName: profile.displayName,
  niche: profile.niche,
  topics: profile.topics,
  city: profile.city,
  about: profile.about,
  hasVerifiedChannel: profile.channels.some((c) => c.ownership.status === 'verified'),
  availability: profile.availability,
  channels: profile.channels.map((c) => ({
    platform: c.platform,
    handle: c.handle,
    url: c.url,
    stats: c.stats,
    ownershipVerified: c.ownership.status === 'verified',
    prices: c.adsAllowed ? c.prices : [],
    id: c.id,
    audience: c.audience ?? null,
    ...(c.availability ? { availability: c.availability } : {}),
  })),
  trust: trustFor(profile.id),
  latestReviews: latestFor(profile.id),
  avatarUrl: profile.avatarUrl ?? null,
  coverUrl: profile.coverUrl ?? null,
  booked: [],
  // У демо-блогера — оба значка для заказчика (ADR 0028).
  badges: profile.id === DEMO_BLOGGER_ID ? ['reliable', 'fastResponder'] : [],
  languages: profile.languages ?? [],
  story: profile.story ?? null,
  portfolio: portfolioOf(profile.id),
  gallery: (profile.gallery ?? []).map((image) => image.url),
  introVideoUrl: profile.introVideoUrl ?? null,
});

/** Фото профиля или обложка: проверенный файл нужного назначения или null — убрать. */
async function setMedia(request: Request, kind: 'avatar' | 'cover') {
  const who = withRole(request, 'blogger');
  if ('error' in who) return who.error;
  const profile = own.get(who.userId);
  if (!profile) return notFound();
  const fileId = (await json(request))['fileId'] as string | null;
  if (fileId) {
    const failed = attachFiles(who.userId, [fileId], kind, `${kind}:${profile.id}`);
    if (failed) return failed;
  }
  const url = fileId ? contentUrl(fileId) : null;
  const saved = bump({ ...profile, ...(kind === 'avatar' ? { avatarUrl: url } : { coverUrl: url }) });
  own.set(who.userId, saved);
  return HttpResponse.json(saved);
}

/** Аудитория по правилам площадки, как на сервере (ADR 0033): код ошибки или null. */
function audienceProblem(platform: Platform, audience: S['AudienceDto']): string | null {
  const ages = (audience.ages ?? []).map(Number);
  const cities = audience.cities ?? [];
  const languages = audience.languages ?? [];
  if (platform === 'telegram') {
    if (audience.femalePercent != null || ages.length > 0 || cities.length > 0) return 'audience.telegram_languages_only';
    const sum = languages.reduce((a, l) => a + Number(l.percent), 0);
    const distinct = new Set(languages.map((l) => l.language)).size === languages.length;
    return languages.length >= 1 && languages.length <= 4 && distinct && sum >= 95 && sum <= 105 ? null : 'audience.languages_invalid';
  }
  const female = audience.femalePercent == null ? NaN : Number(audience.femalePercent);
  if (!(female >= 0 && female <= 100) || languages.length > 0) return 'audience.invalid';
  if (ages.length > 0) {
    const sum = ages.reduce((a, b) => a + b, 0);
    if (ages.length !== AGE_GROUPS[platform].length || sum < 95 || sum > 105) return 'audience.invalid';
  }
  return cities.length <= 3 && cities.reduce((a, c) => a + Number(c.percent), 0) <= 100 ? null : 'audience.invalid';
}

const AUDIENCE_PROBLEMS: Record<string, string> = {
  'audience.invalid': 'Проверьте аудиторию: женщины и мужчины — 0–100 %, возрастные группы в сумме около 100 %, до 3 городов с долей 1–100 %.',
  'audience.languages_invalid': 'Языки подписчиков: от 1 до 4 языков без повторов, доли 1–100 %, в сумме около 100 % — как в статистике канала.',
  'audience.telegram_languages_only': 'Telegram не показывает пол, возраст и города подписчиков — для канала укажите языки подписчиков из статистики.',
};

/** Как отвечает сервер: у сохранённой аудитории — подписи возрастных групп площадки. */
const withAgeGroups = (platform: Platform, audience: S['AudienceDto']): S['AudienceDto'] => ({
  ...audience,
  ageGroups: (audience.ages ?? []).length > 0 ? [...AGE_GROUPS[platform]] : [],
});

/** Дни, когда свободна хоть одна площадка, — как поле availability профиля на сервере. */
const unionOf = (channels: readonly OwnChannel[]): S['DateRangeDto'][] =>
  compressDays(new Set(channels.flatMap((c) => [...expandRanges(c.availability ?? [])])));

const numberOrNull = (value: unknown) => (value === null || value === undefined || value === '' ? null : Number(value));

function pendingReviews(): S['PendingStatsReviewResponse'][] {
  const result: S['PendingStatsReviewResponse'][] = [];
  for (const entry of reviews.values()) {
    if (entry.review.status !== 'pending') continue;
    const profile = allProfiles().find((p) => p.id === entry.profileId);
    const channel = profile?.channels.find((c) => c.id === entry.review.channelId);
    if (!profile || !channel) continue;
    result.push({
      id: entry.review.id,
      channelId: channel.id,
      profileId: profile.id,
      displayName: profile.displayName,
      platform: channel.platform,
      handle: channel.handle,
      url: channel.url,
      current: channel.stats,
      review: entry.review,
    });
  }
  return result;
}

export const allProfiles = () => [demo, ...own.values()];

// ───────── Портфолио (ADR 0029) ─────────
function demoPortfolios() {
  return new Map<string, S['PortfolioItemResponse'][]>([
  [
    DEMO_BLOGGER_ID,
    [
      {
        id: '0190f7a4-7777-7000-8000-000000000001',
        url: 'https://t.me/dilnoza_eats/1520',
        platform: 'telegram',
        caption: 'Заказчик хотел показать новое меню без постановки, сняли за одно утро',
        views: null,
        coverUrl: null,
        fromDeal: true,
        dealOn: '2026-11-20',
      },
      {
        id: '0190f7a4-7777-7000-8000-000000000002',
        url: 'https://www.youtube.com/watch?v=dQw4w9WgXcQ',
        platform: 'youTube',
        caption: 'Обзор уличной еды Чорсу',
        views: 45000,
        coverUrl: null,
        fromDeal: false,
        dealOn: null,
      },
    ],
  ],
]);
}

let portfolios = demoPortfolios();

export const portfolioOf = (profileId: string) => portfolios.get(profileId) ?? [];

/** Работы вошедшего блогера: профиль нужен, работы держим по id профиля. */
function ownPortfolio(request: Request): { error: Response } | { profileId: string; items: S['PortfolioItemResponse'][] } {
  const who = withRole(request, 'blogger');
  if (who.error) return { error: who.error };
  // Без анкеты в заглушке тоже держим работы — по id пользователя (в тестах заказов анкеты нет).
  const key = own.get(who.userId)?.id ?? `user:${who.userId}`;
  const items = portfolios.get(key) ?? [];
  portfolios.set(key, items);
  return { profileId: key, items };
}

const PUBLICATION_HOSTS: Record<string, S['PlatformCode']> = {
  't.me': 'telegram',
  'instagram.com': 'instagram',
  'www.instagram.com': 'instagram',
  'tiktok.com': 'tikTok',
  'www.tiktok.com': 'tikTok',
  'vm.tiktok.com': 'tikTok',
  'youtube.com': 'youTube',
  'www.youtube.com': 'youTube',
  'youtu.be': 'youTube',
};

export const portfolioHandlers = [
  http.get('/api/blogger/portfolio', ({ request }) => {
    const mine = ownPortfolio(request);
    return 'error' in mine ? mine.error : HttpResponse.json(mine.items);
  }),

  http.post('/api/blogger/portfolio', async ({ request }) => {
    const mine = ownPortfolio(request);
    if ('error' in mine) return mine.error;
    const body = await json(request);
    let platform: S['PlatformCode'] | undefined;
    try {
      const url = new URL(str(body['url']));
      platform = url.protocol === 'https:' ? PUBLICATION_HOSTS[url.hostname] : undefined;
    } catch {
      platform = undefined;
    }
    if (!platform) {
      return problem(400, 'portfolio.url_invalid', 'Нужна ссылка https на пост, рилс или видео в Telegram, Instagram, TikTok или YouTube.');
    }
    if (mine.items.length >= 9) return problem(400, 'portfolio.full', 'В портфолио — не больше 9 работ. Удалите одну, чтобы добавить новую.');
    const item: S['PortfolioItemResponse'] = {
      id: newId(),
      url: str(body['url']),
      platform,
      caption: str(body['caption']).trim(),
      views: (body['views'] as number | null | undefined) ?? null,
      coverUrl: null,
      fromDeal: false,
      dealOn: null,
    };
    mine.items.push(item);
    return HttpResponse.json(item, { status: 201 });
  }),

  http.post('/api/blogger/portfolio/deals', async ({ request }) => {
    const mine = ownPortfolio(request);
    if ('error' in mine) return mine.error;
    const body = await json(request);
    const orderId = str(body['orderId']);
    if (mine.items.some((i) => i.id === `deal-${orderId}`)) {
      return problem(409, 'portfolio.order_already_added', 'Эта сделка уже есть в ваших работах.');
    }
    const item: S['PortfolioItemResponse'] = {
      id: `deal-${orderId}`,
      url: 'https://t.me/aziz_tech/77',
      platform: 'telegram',
      caption: '',
      views: null,
      coverUrl: null,
      fromDeal: true,
      dealOn: new Date().toISOString().slice(0, 10),
    };
    mine.items.unshift(item);
    return HttpResponse.json(item, { status: 201 });
  }),

  http.put('/api/blogger/portfolio/:itemId', async ({ request, params }) => {
    const mine = ownPortfolio(request);
    if ('error' in mine) return mine.error;
    const item = mine.items.find((i) => i.id === params['itemId']);
    if (!item) return problem(404, 'portfolio.not_found', 'Работа не найдена.');
    const body = await json(request);
    item.caption = str(body['caption']).trim();
    item.views = (body['views'] as number | null | undefined) ?? null;
    return HttpResponse.json(item);
  }),

  http.put('/api/blogger/portfolio/:itemId/cover', async ({ request, params }) => {
    const mine = ownPortfolio(request);
    if ('error' in mine) return mine.error;
    const item = mine.items.find((i) => i.id === params['itemId']);
    if (!item) return problem(404, 'portfolio.not_found', 'Работа не найдена.');
    const body = await json(request);
    item.coverUrl = body['fileId'] ? `/api/files/${str(body['fileId'])}` : null;
    return HttpResponse.json(item);
  }),

  http.delete('/api/blogger/portfolio/:itemId', ({ request, params }) => {
    const mine = ownPortfolio(request);
    if ('error' in mine) return mine.error;
    const index = mine.items.findIndex((i) => i.id === params['itemId']);
    if (index < 0) return problem(404, 'portfolio.not_found', 'Работа не найдена.');
    mine.items.splice(index, 1);
    return new HttpResponse(null, { status: 204 });
  }),
];

/** Профиль вошедшего блогера — для других заглушек (статистика кабинета). */
export function ownBloggerFor(request: Request): { error: Response } | { profile: ReturnType<typeof allProfiles>[number] | null } {
  const who = withRole(request, 'blogger');
  if (who.error) return { error: who.error };
  return { profile: own.get(who.userId) ?? null };
}

/** Telegram демо-блогера — для персональной цены в тестах и демо. */
export const demoTelegramId = (): string => demo.channels.find((c) => c.platform === 'telegram')?.id ?? '';

/** Для заглушки заказов: чей канал. Демо-профиль Дилнозы «принадлежит» blogger@example.com. */
export function findChannelOwner(channelId: string): { profile: OwnProfile; channel: OwnChannel; userId: string } | null {
  for (const [userId, profile] of own) {
    const channel = profile.channels.find((c) => c.id === channelId);
    if (channel) return { profile, channel, userId };
  }
  const channel = demo.channels.find((c) => c.id === channelId);
  return channel ? { profile: demo, channel, userId: '0190f7a4-0000-7000-8000-000000000001' } : null;
}

export const profileHandlers = [
  http.get('/api/market', () => HttpResponse.json(market)),

  http.get('/api/bloggers/:profileId', ({ params }) => {
    const profile = allProfiles().find((p) => p.id === params['profileId']);
    return profile ? HttpResponse.json(toPublic(profile)) : notFound();
  }),

  http.get('/api/bloggers/:profileId/reviews', ({ request, params }) => {
    const profile = allProfiles().find((p) => p.id === params['profileId']);
    if (!profile) return notFound();
    const page = Math.max(1, Number(new URL(request.url).searchParams.get('page') ?? 1));
    return HttpResponse.json(reviewsPage(profile.id, page));
  }),

  http.get('/api/blogger/profile', ({ request }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const profile = own.get(who.userId);
    return profile ? HttpResponse.json(profile) : notFound();
  }),

  http.put('/api/blogger/profile', async ({ request }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const body = await json(request);
    const current = own.get(who.userId);
    if (current && String(body['version']) !== String(current.version)) return conflict();
    if (str(body['displayName']).trim().length < 2) {
      return problem(400, 'validation.failed', 'Проверьте поля формы.', { displayName: ['От 2 до 80 символов.'] });
    }
    const base = current ?? mockOwnProfile(who.userId, { id: newId(), version: 0 });
    const saved = bump({
      ...base,
      displayName: str(body['displayName']).trim(),
      niche: str(body['niche']).trim(),
      ...(Array.isArray(body['topics']) ? { topics: body['topics'] as S['TopicCode'][] } : {}),
      ...(Array.isArray(body['languages']) ? { languages: body['languages'] as S['ContentLanguageCode'][] } : {}),
      ...(body['story'] && typeof body['story'] === 'object' ? { story: body['story'] as S['ProfileStoryDto'] } : {}),
      city: (body['city'] as string | null) ?? null,
      about: (body['about'] as string | null) ?? null,
      phone: typeof body['phone'] === 'string' ? `+998${body['phone'].replace(/\D/g, '').slice(-9)}` : null,
    });
    own.set(who.userId, saved);
    return HttpResponse.json(saved);
  }),

  http.put('/api/blogger/profile/primary-channel', async ({ request }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const profile = own.get(who.userId);
    const channelId = str((await json(request))['channelId']);
    if (!profile || !findChannel(who.userId, channelId)) return notFound();
    const saved = bump({ ...profile, primaryChannelId: channelId, primaryChannelChosen: true });
    own.set(who.userId, saved);
    return HttpResponse.json(saved);
  }),

  http.post('/api/blogger/channels', async ({ request }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    if (!own.has(who.userId)) return notFound();
    const channel = channelFrom(await json(request));
    if (channel instanceof Response) return channel;
    replaceChannel(who.userId, channel);
    return HttpResponse.json(channel, { status: 201 });
  }),

  http.put('/api/blogger/channels/:channelId', async ({ request, params }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const previous = findChannel(who.userId, str(params['channelId']));
    if (!previous) return notFound();
    const channel = channelFrom(await json(request), previous);
    if (channel instanceof Response) return channel;
    replaceChannel(who.userId, channel);
    return HttpResponse.json(channel);
  }),

  http.delete('/api/blogger/channels/:channelId', ({ request, params }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const profile = own.get(who.userId);
    if (!profile || !findChannel(who.userId, str(params['channelId']))) return notFound();
    own.set(
      who.userId,
      bump({
        ...profile,
        channels: profile.channels.filter((c) => c.id !== params['channelId']),
        primaryChannelId: profile.primaryChannelId === params['channelId'] ? null : (profile.primaryChannelId ?? null),
        primaryChannelChosen: profile.primaryChannelId === params['channelId'] ? false : (profile.primaryChannelChosen ?? false),
      }),
    );
    return new HttpResponse(null, { status: 204 });
  }),

  http.put('/api/blogger/channels/:channelId/prices', async ({ request, params }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const previous = findChannel(who.userId, str(params['channelId']));
    if (!previous) return notFound();
    const prices = (await json(request))['prices'] as S['PriceItemRequest'][];
    const channel: OwnChannel = {
      ...previous,
      prices: prices.map((p) => ({
        format: p.format,
        price: p.price,
        pinHours: p.pinHours ?? null,
        keepDays: p.keepDays ?? null,
        note: p.note ?? null,
        cash: p.cash ?? null,
        dailyLimit: p.dailyLimit ?? 1,
        dayLimits: (previous.prices.find((old) => old.format === p.format)?.dayLimits ?? []).filter(
          (l) => Number(l.dailyLimit) !== Number(p.dailyLimit ?? 1),
        ),
        online: { amount: (BigInt(p.price.amount) - BigInt(p.cash?.amount ?? '0')).toString(), currency: p.price.currency },
      })),
    };
    replaceChannel(who.userId, channel);
    return HttpResponse.json(channel);
  }),

  http.post('/api/blogger/channels/:channelId/stats-actual', ({ request, params }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const previous = findChannel(who.userId, str(params['channelId']));
    if (!previous) return notFound();
    const channel: OwnChannel = { ...previous, stats: { ...previous.stats, statsUpdatedAt: new Date().toISOString() } };
    replaceChannel(who.userId, channel);
    return HttpResponse.json(channel);
  }),

  http.post('/api/blogger/channels/:channelId/ownership-check', ({ request, params }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const previous = findChannel(who.userId, str(params['channelId']));
    if (!previous) return notFound();
    const channel: OwnChannel = {
      ...previous,
      ownership: { ...previous.ownership, status: 'pending', requestedAt: new Date().toISOString(), rejectReason: null },
    };
    replaceChannel(who.userId, channel);
    return HttpResponse.json(channel);
  }),

  http.put('/api/blogger/profile/avatar', ({ request }) => setMedia(request, 'avatar')),
  http.put('/api/blogger/profile/cover', ({ request }) => setMedia(request, 'cover')),

  http.put('/api/blogger/profile/intro-video', async ({ request }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const profile = own.get(who.userId);
    if (!profile) return notFound();
    const fileId = (await json(request))['fileId'] as string | null;
    if (fileId) {
      const failed = attachFiles(who.userId, [fileId], 'introVideo', `intro:${profile.id}`);
      if (failed) return failed;
    }
    const saved = bump({ ...profile, introVideoUrl: fileId ? contentUrl(fileId) : null });
    own.set(who.userId, saved);
    return HttpResponse.json(saved);
  }),

  http.put('/api/blogger/profile/gallery', async ({ request }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const profile = own.get(who.userId);
    if (!profile) return notFound();
    const fileIds = ((await json(request))['fileIds'] as string[] | undefined) ?? [];
    if (fileIds.length > 5 || new Set(fileIds).size !== fileIds.length) {
      return problem(400, 'gallery.invalid', 'В галерее — до 5 разных картинок.');
    }
    const current = profile.gallery ?? [];
    const added = fileIds.filter((id) => !current.some((image) => image.fileId === id));
    if (added.length > 0) {
      const failed = attachFiles(who.userId, added, 'gallery', `gallery:${profile.id}`);
      if (failed) return failed;
    }
    const saved = bump({ ...profile, gallery: fileIds.map((fileId) => ({ fileId, url: contentUrl(fileId) })) });
    own.set(who.userId, saved);
    return HttpResponse.json(saved);
  }),

  http.put('/api/blogger/channels/:channelId/audience', async ({ request, params }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const previous = findChannel(who.userId, str(params['channelId']));
    if (!previous) return notFound();
    const audience = (await json(request))['audience'] as S['AudienceDto'] | null;
    const failed = audience ? audienceProblem(previous.platform, audience) : null;
    if (failed) return problem(400, failed, AUDIENCE_PROBLEMS[failed] ?? 'Проверьте аудиторию.');
    const channel: OwnChannel = {
      ...previous,
      audience: audience ? { audience: withAgeGroups(previous.platform, audience), level: 'declared', updatedAt: new Date().toISOString() } : null,
    };
    replaceChannel(who.userId, channel);
    return HttpResponse.json(channel);
  }),

  http.post('/api/blogger/channels/:channelId/stats-reviews', async ({ request, params }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const profile = own.get(who.userId);
    const channel = findChannel(who.userId, str(params['channelId']));
    if (!profile || !channel) return notFound();
    const body = await json(request);
    const fileIds = (body['fileIds'] as string[] | undefined) ?? [];
    if (fileIds.length === 0 || fileIds.length > 10) {
      return problem(400, 'stats_review.files_required', 'Приложите от 1 до 10 скриншотов или записей экрана статистики.');
    }
    if (channel.ownership.status !== 'verified') {
      return problem(409, 'stats_review.ownership_required', 'Сначала подтвердите, что аккаунт ваш, — потом модератор проверит статистику.');
    }
    if ([...reviews.values()].some((e) => e.review.channelId === channel.id && e.review.status === 'pending')) {
      return problem(409, 'stats_review.already_pending', 'Статистика этой площадки уже на проверке. Дождитесь решения модератора.');
    }
    const id = newId();
    const failed = attachFiles(who.userId, fileIds, 'statsProof', `review:${id}`);
    if (failed) return failed;
    const review: S['StatsReviewResponse'] = {
      id,
      channelId: channel.id,
      status: 'pending',
      subscribers: Number(body['subscribers']),
      averageViews: numberOrNull(body['averageViews']),
      statsPeriodDays: numberOrNull(body['statsPeriodDays']),
      statsPostsCount: numberOrNull(body['statsPostsCount']),
      note: (body['note'] as string | null) ?? null,
      files: fileIds.map((fileId) => attachmentOf(fileId)).filter((file) => file !== null),
      createdAt: new Date().toISOString(),
      reviewedAt: null,
      rejectReason: null,
      audience: (body['audience'] as S['AudienceDto'] | null | undefined) ?? null,
    };
    reviews.set(id, { review, profileId: profile.id });
    replaceChannel(who.userId, { ...channel, latestStatsReview: review });
    return HttpResponse.json(review, { status: 201 });
  }),

  http.put('/api/blogger/availability', async ({ request }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const profile = own.get(who.userId);
    if (!profile) return notFound();
    const body = await json(request);
    if (String(body['version']) !== String(profile.version)) return conflict();
    // Даты у каждой площадки свои (ADR 0033): channelIds — каким площадкам, пусто — всем.
    const ranges = body['ranges'] as S['DateRangeDto'][];
    const asked = (body['channelIds'] as string[] | null | undefined) ?? [];
    const targets = asked.length > 0 ? asked : profile.channels.map((c) => c.id);
    if (targets.some((id) => !profile.channels.some((c) => c.id === id))) return notFound();
    if (targets.length === 0 && ranges.length > 0) {
      return problem(400, 'availability.no_channels', 'Сначала добавьте площадку: свободные даты задаются для каждой площадки отдельно.');
    }
    const channels = profile.channels.map((c) => (targets.includes(c.id) ? { ...c, availability: ranges } : c));
    const saved = bump({ ...profile, channels, availability: unionOf(channels) });
    own.set(who.userId, saved);
    return HttpResponse.json(saved);
  }),

  http.put('/api/blogger/day-limits', async ({ request }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const profile = own.get(who.userId);
    if (!profile) return notFound();
    const body = (await json(request)) as unknown as S['SetDayLimitRequest'];
    if (body.version != null && String(body.version) !== String(profile.version)) return conflict();
    const channel = profile.channels.find((c) => c.id === body.channelId);
    if (!channel) return notFound();
    const price = channel.prices.find((p) => p.format === body.format);
    if (!price) return problem(400, 'day_limit.no_price', 'Сначала укажите цену этого формата в прайсе площадки.');
    const limit = body.dailyLimit == null ? null : Number(body.dailyLimit);
    if (limit !== null && (!Number.isInteger(limit) || limit < 1 || limit > 20)) {
      return problem(400, 'day_limit.invalid', 'Реклам в день — от 1 до 20.');
    }
    const days = new Set(body.days);
    const kept = (price.dayLimits ?? []).filter((l) => !days.has(l.day));
    const added = limit === null || limit === Number(price.dailyLimit) ? [] : [...days].map((day) => ({ day, dailyLimit: limit }));
    const dayLimits = [...kept, ...added].sort((a, b) => a.day.localeCompare(b.day));
    const updated: OwnChannel = {
      ...channel,
      prices: channel.prices.map((p) => (p.format === body.format ? { ...p, dayLimits } : p)),
    };
    const saved = bump({ ...profile, channels: profile.channels.map((c) => (c.id === channel.id ? updated : c)) });
    own.set(who.userId, saved);
    return HttpResponse.json(saved);
  }),

  http.get('/api/companies/:profileId', ({ request, params }) => {
    if (!caller(request)) return unauthorized();
    const company = findCompany(params['profileId']);
    return company ? HttpResponse.json(toPublicCompany(company)) : notFound();
  }),
  http.get('/api/companies/:profileId/reviews', ({ request, params }) => {
    if (!caller(request)) return unauthorized();
    const company = findCompany(params['profileId']);
    if (!company) return notFound();
    return HttpResponse.json(reviewsPage(company.id, Math.max(1, Number(new URL(request.url).searchParams.get('page') ?? 1))));
  }),
  http.get('/api/company/profile', ({ request }) => {
    const who = withRole(request, 'company');
    if ('error' in who) return who.error;
    const company = companies.get(who.userId);
    return company ? HttpResponse.json(company) : notFound();
  }),

  http.put('/api/company/profile', async ({ request }) => {
    const who = withRole(request, 'company');
    if ('error' in who) return who.error;
    const body = await json(request);
    const current = companies.get(who.userId);
    if (current && String(body['version']) !== String(current.version)) return conflict();
    const saved: Company = {
      ...current,
      id: current?.id ?? newId(),
      name: str(body['name']).trim(),
      industry: str(body['industry']).trim(),
      website: (body['website'] as string | null) ?? null,
      city: (body['city'] as string | null) ?? null,
      about: (body['about'] as string | null) ?? null,
      typicalBudget: (body['typicalBudget'] as S['MoneyDto'] | null) ?? null,
      phone: typeof body['phone'] === 'string' ? `+998${body['phone'].replace(/\D/g, '').slice(-9)}` : null,
      version: Number(current?.version ?? 0) + 1,
    };
    companies.set(who.userId, saved);
    return HttpResponse.json(saved);
  }),

  http.put('/api/company/requisites', async ({ request }) => {
    const who = withRole(request, 'company');
    if ('error' in who) return who.error;
    const company = companies.get(who.userId);
    if (!company) return notFound();
    const body = await json(request);
    const legalName = ((body['legalName'] as string | null) ?? '').trim() || null;
    const tin = ((body['tin'] as string | null) ?? '').replace(/\s/g, '') || null;
    if (tin !== null && !/^\d{9}$/.test(tin)) return problem(400, 'validation.failed', 'Проверьте поля формы.', { tin: ['ИНН — 9 цифр.'] });
    if (legalName !== null && (legalName.length < 2 || legalName.length > 200))
      return problem(400, 'validation.failed', 'Проверьте поля формы.', { legalName: ['От 2 до 200 символов.'] });
    const saved: Company = { ...company, legalName, tin, version: Number(company.version) + 1 };
    companies.set(who.userId, saved);
    return HttpResponse.json(saved);
  }),

  http.put('/api/company/profile/logo', async ({ request }) => {
    const who = withRole(request, 'company');
    if ('error' in who) return who.error;
    const company = companies.get(who.userId);
    if (!company) return notFound();
    const fileId = (await json(request))['fileId'] as string | null;
    if (fileId) {
      const failed = attachFiles(who.userId, [fileId], 'companyLogo', `logo:${company.id}`);
      if (failed) return failed;
    }
    const saved: Company = { ...company, logoUrl: fileId ? contentUrl(fileId) : null, version: Number(company.version) + 1 };
    companies.set(who.userId, saved);
    return HttpResponse.json(saved);
  }),

  http.get('/api/moderation/stats-reviews', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    return HttpResponse.json(pendingReviews());
  }),

  ...(['approve', 'reject'] as const).map((action) =>
    http.post(`/api/moderation/stats-reviews/:reviewId/${action}`, async ({ request, params }) => {
      const who = caller(request);
      if (!who) return unauthorized();
      const entry = reviews.get(str(params['reviewId']));
      if (!entry || entry.review.status !== 'pending') {
        return problem(409, 'stats_review.not_pending', 'Заявка не найдена или уже рассмотрена.');
      }
      const body = await json(request);
      const reason = action === 'reject' ? str(body['reason']).trim() : null;
      if (action === 'reject' && !reason) return problem(400, 'validation.failed', 'Напишите блогеру причину.');
      entry.review = {
        ...entry.review,
        status: action === 'approve' ? 'approved' : 'rejected',
        reviewedAt: new Date().toISOString(),
        rejectReason: reason,
      };
      for (const profile of allProfiles()) {
        const channel = profile.channels.find((c) => c.id === entry.review.channelId);
        if (!channel) continue;
        channel.latestStatsReview = entry.review;
        if (action === 'approve') {
          channel.stats = {
            subscribers: Number(body['subscribers']),
            averageViews: numberOrNull(body['averageViews']),
            statsPeriodDays: numberOrNull(body['statsPeriodDays']),
            statsPostsCount: numberOrNull(body['statsPostsCount']),
            statsUpdatedAt: new Date().toISOString(),
            statsLevel: 'screenshots',
          };
          if (entry.review.audience) {
            channel.audience = { audience: entry.review.audience, level: 'screenshots', updatedAt: new Date().toISOString() };
          }
        }
      }
      return new HttpResponse(null, { status: 204 });
    }),
  ),

  http.get('/api/moderation/ownership', ({ request }) => {
    const who = caller(request);
    if (!who) return unauthorized();
    const pending: S['PendingOwnershipResponse'][] = allProfiles().flatMap((profile) =>
      profile.channels
        .filter((c) => c.ownership.status === 'pending')
        .map((c) => ({
          channelId: c.id,
          profileId: profile.id,
          displayName: profile.displayName,
          platform: c.platform,
          handle: c.handle,
          url: c.url,
          code: c.ownership.code,
          requestedAt: c.ownership.requestedAt ?? new Date().toISOString(),
        })),
    );
    return HttpResponse.json(pending);
  }),

  ...(['approve', 'reject'] as const).map((action) =>
    http.post(`/api/moderation/ownership/:channelId/${action}`, async ({ request, params }) => {
      const who = caller(request);
      if (!who) return unauthorized();
      const reason = action === 'reject' ? str((await json(request))['reason']).trim() : null;
      if (action === 'reject' && !reason) {
        return problem(400, 'channel.reject_reason_required', 'Напишите блогеру, что не так (до 300 символов).');
      }
      for (const profile of allProfiles()) {
        const channel = profile.channels.find((c) => c.id === params['channelId']);
        if (!channel) continue;
        channel.ownership =
          action === 'approve'
            ? { ...channel.ownership, status: 'verified', rejectReason: null }
            : { ...channel.ownership, status: 'rejected', rejectReason: reason };
        return new HttpResponse(null, { status: 204 });
      }
      return notFound();
    }),
  ),
];
