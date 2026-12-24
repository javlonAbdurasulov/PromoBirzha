import { keepPreviousData, useQuery, useQueryClient } from '@tanstack/react-query';
import { SlidersHorizontal } from 'lucide-react';
import { useCallback, useEffect, useId, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router';
import { BloggerRow, CATALOG_STATS_PERIOD } from '@/entities';
import { catalogApi, catalogKeys, toSummary, type CatalogPage as Page } from '@/features/catalog/catalogApi';
import {
  activeFilterCount,
  clearFilters,
  maxPage,
  nextPageQuery,
  PAGE_SIZE,
  PER_PAGE_OPTIONS,
  PLATFORMS,
  readFilters,
  rememberedPerPage,
  rememberPerPage,
  SORTS,
  toApiQuery,
  writeFilters,
  type CatalogApiQuery,
  type CatalogFilters,
  type PerPage,
} from '@/features/catalog/catalogFilters';
import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { ProfileLink } from '@/features/profile/ProfileLink';
import { SaveButton } from '@/features/saved/SaveButton';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { AdFormatCode } from '@/shared/api/types';
import { useSession } from '@/shared/auth';
import { plural } from '@/shared/lib/format';
import { prefersSavingData } from '@/shared/lib/network';
import { Button, EmptyState, ErrorState, FormAlert, Select, Skeleton, useBackState } from '@/shared/ui';
import { FiltersPanel } from './FiltersPanel';
import './catalog.css';

const BLOGGERS = { one: 'блогер', few: 'блогера', many: 'блогеров' };
const FALLBACK_FORMATS: Record<string, AdFormatCode[]> = {
  telegram: ['post'],
  instagram: ['post', 'story', 'video'],
  tikTok: ['video'],
  youTube: ['video'],
};

/**
 * Каталог блогеров: площадка и формат сверху, фильтры сбоку, один блогер на строку.
 * Всё состояние — в адресе страницы: подборку можно отправить ссылкой.
 */
export function CatalogPage() {
  const [params, setParams] = useSearchParams();
  const filters = readFilters(params, rememberedPerPage());
  const queryClient = useQueryClient();
  const listRef = useRef<HTMLDivElement>(null);
  const [filtersOpen, setFiltersOpen] = useState(false);
  const panelId = useId();

  const update = useCallback(
    (patch: Partial<CatalogFilters>, options: { keepPage?: boolean } = {}) => {
      setParams(
        (current) => {
          const next = { ...readFilters(current, rememberedPerPage()), ...patch };
          if (!options.keepPage) next.page = patch.page ?? 1;
          return writeFilters(next);
        },
        { replace: !('page' in patch) && !('platform' in patch) },
      );
    },
    [setParams],
  );

  const market = useQuery({ queryKey: profileKeys.market, queryFn: profileApi.market, staleTime: Infinity });
  const query = toApiQuery(filters);
  const page = useQuery({
    queryKey: catalogKeys.search(query),
    queryFn: ({ signal }) => catalogApi.search(query, signal),
    placeholderData: keepPreviousData,
    retry: (count, error) => !(error instanceof ApiError && error.status === 400) && count < 2,
  });
  // Пока человек смотрит страницу, следующая тихо загружается: «Дальше» открывается без ожидания (ADR 0027).
  const next = nextPageQuery(query, page.data && !page.isPlaceholderData ? page.data : undefined);
  const nextKey = next ? JSON.stringify(next) : null;
  useEffect(() => {
    if (!nextKey || prefersSavingData()) return;
    const nextQuery = JSON.parse(nextKey) as CatalogApiQuery;
    void queryClient.prefetchQuery({
      queryKey: catalogKeys.search(nextQuery),
      queryFn: ({ signal }) => catalogApi.search(nextQuery, signal, true),
      staleTime: 30_000,
    });
  }, [nextKey, queryClient]);

  const facets = useQuery({
    queryKey: catalogKeys.facets(filters.platform),
    queryFn: ({ signal }) => catalogApi.facets(filters.platform, signal),
    staleTime: 5 * 60_000,
  });

  const platformInfo = market.data?.platforms.find((p) => p.code === filters.platform);
  const formats = platformInfo?.formats ?? FALLBACK_FORMATS[filters.platform] ?? ['post'];
  // Последний полученный список: при ошибке TanStack Query убирает прежние данные, а человек должен их видеть.
  const [lastLoaded, setLastLoaded] = useState<Page | undefined>(undefined);
  if (page.data && !page.isPlaceholderData && page.data !== lastLoaded) setLastLoaded(page.data);
  const shown = page.data ?? (page.isError ? lastLoaded : undefined);

  const format = page.data?.format ?? filters.format ?? formats[0] ?? 'post';
  const allowedPlatforms = PLATFORMS.filter((code) => market.data?.platforms.find((p) => p.code === code)?.adsAllowed ?? true);

  const goToPage = (next: number) => {
    update({ page: next }, { keepPage: true });
    listRef.current?.scrollIntoView({ block: 'start', behavior: 'smooth' });
  };

  const active = activeFilterCount(filters);
  const session = useSession();
  const isBlogger = session.status === 'authenticated' && session.user.role === 'blogger';
  const isCompany = session.status === 'authenticated' && session.user.role === 'company';

  return (
    <div className="page catalog">
      <header className="catalog__head">
        <h1 className="page__title">Блогеры</h1>
        <p className="page__lead">Выберите площадку и формат — сравним блогеров по одной цене и одному охвату.</p>
        {(isCompany || isBlogger) && (
          <p className="catalog__legend">
            <Link to="/my-bloggers">Мои блогеры</Link> — избранные и те, с кем вы уже работали.
          </p>
        )}
        {isCompany && (
          <p className="catalog__legend">
            Не хотите искать сами? <Link to="/tasks/new">Разместите задание</Link> — блогеры откликнутся со своей ценой.
          </p>
        )}
      </header>

      <nav className="catalog__platforms" aria-label="Площадка">
        {allowedPlatforms.map((code) => (
          <button
            key={code}
            type="button"
            className="catalog__platform"
            aria-pressed={filters.platform === code}
            onClick={() => update({ platform: code, format: null, city: '' })}
          >
            {PLATFORM_LABEL[code]}
          </button>
        ))}
      </nav>

      {formats.length > 1 && (
        <div className="catalog__formats" role="group" aria-label="Формат рекламы">
          {formats.map((code) => (
            <button
              key={code}
              type="button"
              className="catalog__format"
              aria-pressed={format === code}
              onClick={() => update({ format: code })}
            >
              {formatLabel(filters.platform, code)}
            </button>
          ))}
        </div>
      )}

      <div className="catalog__layout">
        <div className="catalog__aside">
          <Button
            variant="secondary"
            className="catalog__filters-toggle"
            icon={<SlidersHorizontal size={16} strokeWidth={1.75} />}
            aria-expanded={filtersOpen}
            aria-controls={panelId}
            onClick={() => setFiltersOpen((open) => !open)}
          >
            {active > 0 ? `Фильтры (${active})` : 'Фильтры'}
          </Button>
          <FiltersPanel
            id={panelId}
            open={filtersOpen}
            filters={filters}
            cities={facets.data?.cities ?? []}
            onChange={update}
            onClear={() => setParams(writeFilters(clearFilters(filters)), { replace: true })}
          />
        </div>

        <section className="catalog__results" aria-labelledby="catalog-results" ref={listRef}>
          <div className="catalog__toolbar">
            <h2 id="catalog-results" className="catalog__count" aria-live="polite">
              {shown ? countText(shown) : 'Ищем блогеров'}
            </h2>
            <Select
              label="Порядок"
              className="catalog__sort"
              value={filters.sort}
              options={SORTS.map((s) => ({ value: s.value, label: s.label }))}
              onChange={(event) => update({ sort: event.target.value as CatalogFilters['sort'] })}
            />
            <Select
              label="На странице"
              className="catalog__per-page"
              value={String(filters.perPage)}
              options={PER_PAGE_OPTIONS.map((n) => ({ value: String(n), label: `по ${n}` }))}
              onChange={(event) => {
                const perPage = Number(event.target.value) as PerPage;
                rememberPerPage(perPage);
                update({ perPage });
              }}
            />
          </div>

          <p className="catalog__legend">
            {formatLabel(filters.platform, format)}: цена за одно размещение. Просмотры — в среднем на одну публикацию за{' '}
            {CATALOG_STATS_PERIOD} дней; другой период указан рядом с цифрой.
          </p>

          <Results
            page={shown}
            isPending={page.isPending}
            error={page.error}
            isUpdating={page.isPlaceholderData && page.isFetching}
            onRetry={() => void page.refetch()}
            onClear={() => setParams(writeFilters(clearFilters(filters)), { replace: true })}
            hasFilters={active > 0}
          />

          {shown && <Pager page={shown} onGo={goToPage} />}
        </section>
      </div>
    </div>
  );
}

function countText(page: Page): string {
  const total = toNumber(page.total) ?? 0;
  return total === 0 ? 'Никого не нашли' : `Нашли ${plural(total, BLOGGERS)}`;
}

interface ResultsProps {
  page: Page | undefined;
  isPending: boolean;
  /** На экране прежний список, новый по свежим фильтрам ещё грузится. */
  isUpdating: boolean;
  error: Error | null;
  hasFilters: boolean;
  onRetry: () => void;
  onClear: () => void;
}

function Results({ page, isPending, isUpdating, error, hasFilters, onRetry, onClear }: ResultsProps) {
  const back = useBackState('Каталог');
  if (error instanceof ApiError && error.status === 400) {
    return (
      <FormAlert>
        <strong>В ссылке неподходящие фильтры.</strong>
        <span>{Object.values(error.fieldErrors).flat()[0] ?? error.message}</span>
        <Button variant="secondary" onClick={onClear}>
          Сбросить фильтры
        </Button>
      </FormAlert>
    );
  }

  if (error && !page) {
    return <ErrorState error={error instanceof ApiError ? error : new ApiError('unexpected', 'Не удалось загрузить каталог.')} onRetry={onRetry} />;
  }

  if (isPending || !page) {
    return (
      <div className="catalog__list" aria-hidden="true">
        {[0, 1, 2, 3].map((i) => (
          <Skeleton key={i} height={104} />
        ))}
      </div>
    );
  }

  if (page.items.length === 0) {
    return (
      <EmptyState
        title={hasFilters ? 'С такими фильтрами никого нет' : 'Здесь пока никого нет'}
        description={
          hasFilters
            ? 'Уберите часть фильтров или поднимите цену — список сразу обновится.'
            : 'Блогеры появятся, когда укажут цену этого формата. Попробуйте другую площадку или формат.'
        }
        action={
          hasFilters ? (
            <Button variant="secondary" onClick={onClear}>
              Сбросить фильтры
            </Button>
          ) : undefined
        }
      />
    );
  }

  return (
    <>
      {/* Новый список не пришёл — показываем прежний, но честно говорим, что он не по новым фильтрам. */}
      {error && (
        <FormAlert>
          <span>
            {error instanceof ApiError ? error.message : 'Не удалось обновить список.'} Ниже — результаты по прежним фильтрам.
          </span>
          <Button variant="secondary" onClick={onRetry}>
            Повторить
          </Button>
        </FormAlert>
      )}
      {isUpdating && (
        <p className="catalog__updating" role="status">
          Обновляем список…
        </p>
      )}
    <ol className="catalog__list" aria-busy={isUpdating} data-stale={isUpdating || error ? true : undefined}>
      {page.items.map((item) => {
        const blogger = toSummary(item);
        return (
          <li key={item.profileId}>
            <BloggerRow
              blogger={blogger}
              headingLevel={3}
              action={
                <span className="row-actions">
                <SaveButton profileId={item.profileId} name={`@${item.channel.handle}`} />
                <ProfileLink className="btn btn--secondary" profileId={item.profileId} state={back} aria-label={`Профиль: @${item.channel.handle}`}>
                  <span className="btn__label">Профиль</span>
                </ProfileLink>
                </span>
              }
            />
          </li>
        );
      })}
    </ol>
    </>
  );
}

function Pager({ page, onGo }: { page: Page; onGo: (page: number) => void }) {
  const total = toNumber(page.total) ?? 0;
  const current = toNumber(page.page) ?? 1;
  const size = toNumber(page.pageSize) ?? PAGE_SIZE;
  const pages = Math.min(maxPage(size), Math.ceil(total / size));
  if (pages <= 1) return null;

  const from = (current - 1) * size + 1;
  const to = Math.min(total, current * size);

  return (
    <nav className="catalog__pager" aria-label="Страницы">
      <Button variant="secondary" disabled={current <= 1} onClick={() => onGo(current - 1)}>
        Назад
      </Button>
      <span className="catalog__pager-info">
        {from}–{to} из {total}
      </span>
      <Button variant="secondary" disabled={current >= pages} onClick={() => onGo(current + 1)}>
        Дальше
      </Button>
    </nav>
  );
}
