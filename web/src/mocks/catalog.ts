import { http, HttpResponse } from 'msw';
import type { components } from '@/shared/api/schema';
import { problem } from './auth';
import { allProfiles } from './profiles';
import { trustFor } from './trust';

/**
 * Заглушка каталога: строки собираются из профилей заглушки (Дилноза и созданные в тестах)
 * и десятка статичных блогеров, чтобы в режиме dev:mocks было что листать.
 * Фильтры и сортировки — упрощённые, как на сервере: один блогер — одна строка.
 */
type S = components['schemas'];
type Item = S['CatalogItemResponse'];

const DAY = 86_400_000;
const inDays = (days: number) => new Date(Date.now() + days * DAY).toISOString().slice(0, 10);

const NAMES: readonly (readonly [string, string, string | null, readonly S['TopicCode'][]])[] = [
  ['Азиз Рахимов', 'IT и гаджеты', 'Ташкент', ['tech']],
  ['Мадина Алиева', 'Красота и уход', 'Самарканд', ['beauty', 'lifestyle']],
  ['Жасур Турсунов', 'Авто', 'Ташкент', ['auto']],
  ['Нигора Саидова', 'Мама и дети', 'Бухара', ['family']],
  ['Отабек Хамидов', 'Финансы и бизнес', 'Ташкент', ['business']],
  ['Гульноза Эргашева', 'Путешествия', null, ['travel', 'food']],
  ['Санжар Мирзаев', 'Юмор', 'Наманган', ['humor']],
  ['Камола Исмоилова', 'Мода и стиль', 'Ташкент', ['fashion', 'beauty']],
  ['Бехзод Назаров', 'Спорт и здоровье', 'Фергана', ['fitness', 'health']],
  ['Севара Убайдуллаева', 'Образование', 'Ташкент', ['education']],
];

const LEVELS: S['StatsLevel'][] = ['declared', 'screenshots', 'declared', 'deals', 'declared', 'verified'];

export function staticItems(platform: S['PlatformCode'], format: S['AdFormatCode']): Item[] {
  return NAMES.map(([name, niche, city, topics], i) => {
    const subscribers = 4_000 + ((i * 37_919) % 180_000);
    const views = i === 6 ? null : Math.round(subscribers * (0.12 + (i % 4) * 0.06));
    const handle = `blogger_${i + 1}`;
    return {
      profileId: `0190f7a4-4444-7000-8000-${String(i + 1).padStart(12, '0')}`,
      displayName: name,
      niche,
      topics: [...topics],
      city,
      channel: {
        platform,
        handle,
        url: `https://t.me/${handle}`,
        subscribers,
        averageViews: views,
        statsPeriodDays: views === null ? null : i === 4 ? 7 : 30,
        statsLevel: LEVELS[i % LEVELS.length] ?? 'declared',
        ownershipVerified: i % 3 !== 2,
      },
      price: {
        format,
        price: { amount: String(Math.max(300_000, Math.round(subscribers * 25 / 50_000) * 50_000) * 100), currency: 'UZS' },
        pinHours: format === 'story' ? null : i % 2 === 0 ? 24 : 0,
        keepDays: format === 'story' ? null : 7,
        note: null,
        dailyLimit: 1,
      },
      nextFreeDate: i % 5 === 3 ? null : inDays(1 + (i % 6)),
      // Часть блогеров — новые на платформе: без сделок и отзывов.
      trust: i % 4 === 1 ? { rating: null, reviews: 0, completedDeals: 0 } : { rating: [4.9, 4.6, 5, 4.2][i % 4] ?? 4.8, reviews: 3 + (i % 9), completedDeals: 5 + (i % 13) },
      // Значки для заказчика (ADR 0028): у части блогеров — «Надёжный» и «Быстро отвечает».
      badges: [...(i % 4 === 0 ? (['reliable'] as const) : []), ...(i % 3 === 0 ? (['fastResponder'] as const) : [])],
    };
  });
}

function profileItems(platform: S['PlatformCode'], format: S['AdFormatCode']): Item[] {
  const today = inDays(0);
  return allProfiles().flatMap((profile) => {
    const channel = profile.channels
      .filter((c) => c.platform === platform && c.prices.some((p) => p.format === format))
      .sort((a, b) => Number(b.ownership.status === 'verified') - Number(a.ownership.status === 'verified'))[0];
    const price = channel?.prices.find((p) => p.format === format);
    if (!channel || !price) return [];
    const next = profile.availability.filter((r) => r.to >= today).map((r) => (r.from > today ? r.from : today)).sort()[0];
    return [
      {
        profileId: profile.id,
        displayName: profile.displayName,
        niche: profile.niche,
        topics: profile.topics,
        city: profile.city,
        channel: {
          platform,
          handle: channel.handle,
          url: channel.url,
          subscribers: channel.stats.subscribers,
          averageViews: channel.stats.averageViews,
          statsPeriodDays: channel.stats.statsPeriodDays,
          statsLevel: channel.stats.statsLevel,
          ownershipVerified: channel.ownership.status === 'verified',
        },
        price,
        nextFreeDate: next ?? null,
        trust: trustFor(profile.id),
      },
    ];
  });
}

const FORMATS: Record<S['PlatformCode'], S['AdFormatCode'][]> = {
  telegram: ['post'],
  instagram: ['post', 'story', 'video'],
  tikTok: ['video'],
  youTube: ['video'],
};

/** Языки контента для фильтра заглушки: у профилей — из анкеты, у статичных — по очереди узбекский, русский, оба. */
const LANGUAGE_OF = {
  get: (profileId: string): string[] => {
    const profile = allProfiles().find((p) => p.id === profileId);
    if (profile) return profile.languages ?? [];
    const index = Number(profileId.slice(-2)) || 0;
    return [['uzbek'], ['russian'], ['uzbek', 'russian']][index % 3] ?? [];
  },
};

const num = (value: number | string | null) => (value === null ? null : Number(value));

export const catalogHandlers = [
  http.get('/api/catalog/bloggers', ({ request }) => {
    const url = new URL(request.url);
    const get = (name: string) => url.searchParams.get(name);
    const platform = (get('platform') ?? 'telegram') as S['PlatformCode'];
    if (!(platform in FORMATS)) {
      return problem(400, 'validation.failed', 'Проверьте поля формы.', { platform: ['Площадка: telegram, instagram, tikTok или youTube.'] });
    }
    const format = (get('format') ?? FORMATS[platform][0]) as S['AdFormatCode'];
    if (!FORMATS[platform].includes(format)) {
      return problem(400, 'validation.failed', 'Проверьте поля формы.', { format: ['У этой площадки нет такого формата.'] });
    }

    const q = get('q')?.toLowerCase();
    const city = get('city')?.toLowerCase();
    const topic = get('topic');
    const language = get('language');
    const minViews = get('minViews');
    const minSubscribers = get('minSubscribers');
    const maxPrice = get('maxPrice');
    const sort = (get('sort') ?? 'recommended') as S['CatalogSort'];
    const page = Number(get('page') ?? 1);
    const pageSize = Number(get('pageSize') ?? 20);

    let items = [...profileItems(platform, format), ...staticItems(platform, format)].filter(
      (item) =>
        (!q || `${item.displayName} ${item.niche} ${item.channel.handle}`.toLowerCase().includes(q)) &&
        (!city || item.city?.toLowerCase() === city) &&
        (!topic || item.topics.some((t) => t.toLowerCase() === topic.toLowerCase())) &&
        (!language || (LANGUAGE_OF.get(item.profileId) ?? []).includes(language)) &&
        (!minViews || (num(item.channel.averageViews) ?? -1) >= Number(minViews)) &&
        (!minSubscribers || Number(item.channel.subscribers) >= Number(minSubscribers)) &&
        (!maxPrice || BigInt(item.price.price.amount) <= BigInt(maxPrice)) &&
        (get('verifiedOnly') !== 'true' || item.channel.ownershipVerified) &&
        (!get('freeFrom') || (item.nextFreeDate !== null && item.nextFreeDate <= (get('freeTo') ?? get('freeFrom') ?? ''))),
    );

    const views = (item: Item) => num(item.channel.averageViews) ?? -1;
    items = items.sort((a, b) => {
      switch (sort) {
        case 'priceAsc':
          return Number(BigInt(a.price.price.amount) - BigInt(b.price.price.amount));
        case 'viewsDesc':
          return views(b) - views(a);
        case 'subscribersDesc':
          return Number(b.channel.subscribers) - Number(a.channel.subscribers);
        default:
          return Number(b.channel.ownershipVerified) - Number(a.channel.ownershipVerified) || views(b) - views(a);
      }
    });

    const body: S['CatalogPageResponse'] = {
      items: items.slice((page - 1) * pageSize, page * pageSize),
      total: items.length,
      page,
      pageSize,
      platform,
      format,
      sort,
    };
    return HttpResponse.json(body);
  }),

  http.get('/api/catalog/facets', ({ request }) => {
    const platform = (new URL(request.url).searchParams.get('platform') ?? 'telegram') as S['PlatformCode'];
    const items = [...profileItems(platform, FORMATS[platform][0] ?? 'post'), ...staticItems(platform, 'post')];
    const count = (values: (string | null)[]) =>
      [...values.reduce((map, v) => (v ? map.set(v, (map.get(v) ?? 0) + 1) : map), new Map<string, number>())]
        .sort((a, b) => b[1] - a[1])
        .map(([value, n]) => ({ value, count: n }));
    const body: S['CatalogFacetsResponse'] = {
      platform,
      cities: count(items.map((i) => i.city)),
      niches: count(items.map((i) => i.niche)),
    };
    return HttpResponse.json(body);
  }),
];
