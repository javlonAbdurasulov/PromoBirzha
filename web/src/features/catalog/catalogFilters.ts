import type { AdFormatCode, ContentLanguageCode, PlatformCode, TopicCode } from '@/shared/api/types';
import { isLanguageCode } from '@/features/profile/languages';
import { sumsToMinor } from '@/features/profile/money';
import { isTopicCode } from './topics';

export type CatalogSort = 'recommended' | 'priceAsc' | 'viewsDesc' | 'subscribersDesc';

/**
 * Фильтры каталога — в адресной строке, чтобы подборку можно было отправить ссылкой и вернуться «назад».
 * Цена в ссылке — в сумах, как её вводит человек; в API уходит в минимальных единицах.
 */
export interface CatalogFilters {
  platform: PlatformCode;
  /** null — первый формат площадки (решает сервер). */
  format: AdFormatCode | null;
  q: string;
  /** Тематика из общего списка; '' — любая. */
  topic: TopicCode | '';
  /** Язык контента (ADR 0029); '' — любой. */
  language: ContentLanguageCode | '';
  city: string;
  minViews: string;
  minSubscribers: string;
  maxPriceSums: string;
  freeFrom: string;
  freeTo: string;
  verifiedOnly: boolean;
  sort: CatalogSort;
  /** Сколько блогеров на странице: 5, 10, 15 или 20 — больше сервер не отдаёт (ADR 0027). */
  perPage: PerPage;
  page: number;
}

export const PER_PAGE_OPTIONS = [5, 10, 15, 20] as const;
export type PerPage = (typeof PER_PAGE_OPTIONS)[number];
export const PAGE_SIZE: PerPage = 20;

/** Дальше первой тысячи строк не листаем (как и сервер): по 20 — 50 страниц, по 5 — 200. */
export const MAX_ROWS = 1000;

export const maxPage = (perPage: number): number => Math.floor(MAX_ROWS / perPage);

const PER_PAGE_KEY = 'catalog.perPage';

const toPerPage = (value: string | null): PerPage | null => {
  const number = Number(value);
  return PER_PAGE_OPTIONS.find((option) => option === number) ?? null;
};

/** Выбор «по сколько» запоминаем в браузере: в следующий раз каталог откроется так же. */
export function rememberedPerPage(): PerPage {
  try {
    return toPerPage(localStorage.getItem(PER_PAGE_KEY)) ?? PAGE_SIZE;
  } catch {
    return PAGE_SIZE;
  }
}

export function rememberPerPage(perPage: PerPage): void {
  try {
    localStorage.setItem(PER_PAGE_KEY, String(perPage));
  } catch {
    // Хранилище недоступно (приватный режим) — выбор действует до перехода со страницы.
  }
}

export const PLATFORMS: readonly PlatformCode[] = ['telegram', 'instagram', 'tikTok', 'youTube'];

export const SORTS: readonly { value: CatalogSort; label: string }[] = [
  { value: 'recommended', label: 'Сначала проверенные' },
  { value: 'priceAsc', label: 'Сначала дешевле' },
  { value: 'viewsDesc', label: 'Больше просмотров' },
  { value: 'subscribersDesc', label: 'Больше подписчиков' },
];

const FORMATS: readonly AdFormatCode[] = ['post', 'story', 'video'];
const DIGITS = /^\d+$/;
const DATE = /^\d{4}-\d{2}-\d{2}$/;

const pick = <T extends string>(value: string | null, allowed: readonly T[], fallback: T): T =>
  allowed.includes(value as T) ? (value as T) : fallback;

const digits = (value: string | null) => (value && DIGITS.test(value) ? value : '');
const date = (value: string | null) => (value && DATE.test(value) ? value : '');

/**
 * Ссылку правят руками: всё непонятное молча заменяем умолчанием, а не показываем ошибку.
 * defaultPerPage — «по сколько», если в ссылке не указано (запомненный выбор человека).
 */
export function readFilters(params: URLSearchParams, defaultPerPage: PerPage = PAGE_SIZE): CatalogFilters {
  const page = Number(params.get('page'));
  const perPage = toPerPage(params.get('perPage')) ?? defaultPerPage;
  return {
    platform: pick(params.get('platform'), PLATFORMS, 'telegram'),
    format: FORMATS.includes(params.get('format') as AdFormatCode) ? (params.get('format') as AdFormatCode) : null,
    q: (params.get('q') ?? '').slice(0, 60),
    topic: isTopicCode(params.get('topic')) ? (params.get('topic') as TopicCode) : '',
    language: isLanguageCode(params.get('language')) ? (params.get('language') as ContentLanguageCode) : '',
    city: (params.get('city') ?? '').slice(0, 80),
    minViews: digits(params.get('minViews')),
    minSubscribers: digits(params.get('minSubscribers')),
    maxPriceSums: digits(params.get('maxPrice')),
    freeFrom: date(params.get('freeFrom')),
    freeTo: date(params.get('freeTo')),
    verifiedOnly: params.get('verifiedOnly') === 'true',
    sort: pick(params.get('sort'), SORTS.map((s) => s.value), 'recommended'),
    perPage,
    page: Number.isInteger(page) && page >= 1 && page <= maxPage(perPage) ? page : 1,
  };
}

/** Обратно в ссылку: только то, что отличается от умолчаний, — адрес остаётся коротким. */
export function writeFilters(filters: CatalogFilters): URLSearchParams {
  const params = new URLSearchParams();
  if (filters.platform !== 'telegram') params.set('platform', filters.platform);
  if (filters.format) params.set('format', filters.format);
  if (filters.q.trim()) params.set('q', filters.q.trim());
  if (filters.topic) params.set('topic', filters.topic);
  if (filters.language) params.set('language', filters.language);
  if (filters.city) params.set('city', filters.city);
  if (filters.minViews) params.set('minViews', filters.minViews);
  if (filters.minSubscribers) params.set('minSubscribers', filters.minSubscribers);
  if (filters.maxPriceSums) params.set('maxPrice', filters.maxPriceSums);
  if (filters.freeFrom) params.set('freeFrom', filters.freeFrom);
  if (filters.freeTo) params.set('freeTo', filters.freeTo);
  if (filters.verifiedOnly) params.set('verifiedOnly', 'true');
  if (filters.sort !== 'recommended') params.set('sort', filters.sort);
  if (filters.perPage !== PAGE_SIZE) params.set('perPage', String(filters.perPage));
  if (filters.page > 1) params.set('page', String(filters.page));
  return params;
}

export interface CatalogApiQuery {
  platform: PlatformCode;
  format?: AdFormatCode;
  q?: string;
  topic?: TopicCode;
  language?: ContentLanguageCode;
  city?: string;
  minViews?: string;
  minSubscribers?: string;
  maxPrice?: string;
  freeFrom?: string;
  freeTo?: string;
  verifiedOnly?: string;
  sort?: CatalogSort;
  page?: string;
  pageSize: string;
}

/** Запрос к API. Пустые фильтры не отправляем: ключ кэша и ссылка в логах — короче. */
export function toApiQuery(filters: CatalogFilters): CatalogApiQuery {
  const query: CatalogApiQuery = { platform: filters.platform, pageSize: String(filters.perPage) };
  if (filters.format) query.format = filters.format;
  if (filters.q.trim()) query.q = filters.q.trim();
  if (filters.topic) query.topic = filters.topic;
  if (filters.language) query.language = filters.language;
  if (filters.city) query.city = filters.city;
  if (filters.minViews) query.minViews = filters.minViews;
  if (filters.minSubscribers) query.minSubscribers = filters.minSubscribers;
  const maxPrice = filters.maxPriceSums ? sumsToMinor(filters.maxPriceSums) : null;
  if (maxPrice) query.maxPrice = maxPrice;
  if (filters.freeFrom) query.freeFrom = filters.freeFrom;
  if (filters.freeTo) query.freeTo = filters.freeTo;
  if (filters.verifiedOnly) query.verifiedOnly = 'true';
  if (filters.sort !== 'recommended') query.sort = filters.sort;
  if (filters.page > 1) query.page = String(filters.page);
  return query;
}

/**
 * Запрос следующей страницы — чтобы загрузить её заранее, пока человек смотрит текущую.
 * null — следующей нет (последняя страница или дальше тысячи строк).
 */
export function nextPageQuery(query: CatalogApiQuery, page: { total: number | string; page: number | string; pageSize: number | string } | undefined): CatalogApiQuery | null {
  if (!page) return null;
  const size = Number(page.pageSize) || PAGE_SIZE;
  const current = Number(page.page) || 1;
  const pages = Math.min(maxPage(size), Math.ceil((Number(page.total) || 0) / size));
  return current < pages ? { ...query, page: String(current + 1) } : null;
}

/** Сколько фильтров включено — для кнопки «Фильтры (3)» на телефоне. Площадка, формат и сортировка не считаются. */
export function activeFilterCount(filters: CatalogFilters): number {
  return [
    filters.q.trim(),
    filters.topic,
    filters.language,
    filters.city,
    filters.minViews,
    filters.minSubscribers,
    filters.maxPriceSums,
    filters.freeFrom || filters.freeTo,
    filters.verifiedOnly,
  ].filter(Boolean).length;
}

/** Сбросить фильтры, но остаться на той же площадке и формате. */
export function clearFilters(filters: CatalogFilters): CatalogFilters {
  return {
    ...filters,
    q: '',
    topic: '',
    language: '',
    city: '',
    minViews: '',
    minSubscribers: '',
    maxPriceSums: '',
    freeFrom: '',
    freeTo: '',
    verifiedOnly: false,
    page: 1,
  };
}
