import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';
import { caller, json, problem, str, unauthorized } from './auth';
import { latestFor, reviewsPage, trustFor } from './trust';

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
    city: 'Ташкент',
    about: 'Пишу про кафе и уличную еду Ташкента. Аудитория — 20–35 лет, в основном Ташкент и Самарканд.',
    timeZone: 'Asia/Tashkent',
    hasVerifiedChannel: true,
    version: 7,
    availability: [
      { from: inDays(2), to: inDays(4) },
      { from: inDays(9), to: inDays(9) },
    ],
    channels: [
      {
        id: newId(),
        platform: 'telegram',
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
        prices: [{ format: 'post', price: { amount: '120000000', currency: 'UZS' }, pinHours: 24, keepDays: 7, note: null }],
      },
      {
        id: newId(),
        platform: 'instagram',
        handle: 'dilnoza.eats',
        url: URLS.instagram('dilnoza.eats'),
        adsAllowed: true,
        stats: {
          subscribers: 31500,
          averageViews: 9800,
          statsPeriodDays: 30,
          statsPostsCount: 14,
          statsUpdatedAt: new Date().toISOString(),
          statsLevel: 'declared',
        },
        ownership: { status: 'pending', code: 'PB-X7B3ND', requestedAt: new Date().toISOString(), rejectReason: null },
        prices: [
          { format: 'story', price: { amount: '60000000', currency: 'UZS' }, pinHours: null, keepDays: null, note: null },
          { format: 'video', price: { amount: '250000000', currency: 'UZS' }, pinHours: null, keepDays: 30, note: null },
        ],
      },
    ],
  };
}

let own = new Map<string, OwnProfile>();
let companies = new Map<string, Company>();
let demo = demoProfile();

export function resetProfileMocks(): void {
  counter = 0;
  own = new Map();
  companies = new Map();
  demo = demoProfile();
}

/** Для тестов: у блогера уже есть профиль (по умолчанию — пустой, без площадок). */
export function mockOwnProfile(userId: string, patch: Partial<OwnProfile> = {}): OwnProfile {
  const profile: OwnProfile = {
    id: '0190f7a4-3333-7000-8000-000000000001',
    displayName: 'Азиз Рахимов',
    niche: 'IT и гаджеты',
    city: null,
    about: null,
    timeZone: 'Asia/Tashkent',
    hasVerifiedChannel: false,
    version: 1,
    availability: [],
    channels: [],
    ...patch,
  };
  own.set(userId, profile);
  return profile;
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

const normalizeHandle = (input: string) =>
  input
    .trim()
    .replace(/^https?:\/\/(www\.)?[^/]+\//i, '')
    .replace(/^@/, '')
    .replace(/\/.*$/, '')
    .toLowerCase();

function channelFrom(body: Record<string, unknown>, previous?: OwnChannel): OwnChannel | Response {
  const platform = (previous?.platform ?? body['platform']) as Platform;
  const handle = normalizeHandle(str(body['handle']));
  if (!/^[a-z0-9._]{2,64}$/.test(handle)) {
    return problem(400, 'validation.failed', 'Проверьте поля формы.', { handle: ['Это не похоже на адрес аккаунта.'] });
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
  })),
  trust: trustFor(profile.id),
  latestReviews: latestFor(profile.id),
});

export const allProfiles = () => [demo, ...own.values()];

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
      city: (body['city'] as string | null) ?? null,
      about: (body['about'] as string | null) ?? null,
      timeZone: str(body['timeZone']) || 'Asia/Tashkent',
    });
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
    own.set(who.userId, bump({ ...profile, channels: profile.channels.filter((c) => c.id !== params['channelId']) }));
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
      prices: prices.map((p) => ({ format: p.format, price: p.price, pinHours: p.pinHours ?? null, keepDays: p.keepDays ?? null, note: p.note ?? null })),
    };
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

  http.put('/api/blogger/availability', async ({ request }) => {
    const who = withRole(request, 'blogger');
    if ('error' in who) return who.error;
    const profile = own.get(who.userId);
    if (!profile) return notFound();
    const body = await json(request);
    if (String(body['version']) !== String(profile.version)) return conflict();
    const saved = bump({ ...profile, availability: body['ranges'] as S['DateRangeDto'][] });
    own.set(who.userId, saved);
    return HttpResponse.json(saved);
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
      id: current?.id ?? newId(),
      name: str(body['name']).trim(),
      industry: str(body['industry']).trim(),
      website: (body['website'] as string | null) ?? null,
      city: (body['city'] as string | null) ?? null,
      about: (body['about'] as string | null) ?? null,
      typicalBudget: (body['typicalBudget'] as S['MoneyDto'] | null) ?? null,
      version: Number(current?.version ?? 0) + 1,
    };
    companies.set(who.userId, saved);
    return HttpResponse.json(saved);
  }),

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
