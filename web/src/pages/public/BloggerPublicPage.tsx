import { useQuery, useQueryClient } from '@tanstack/react-query';
import { ExternalLink, ShieldCheck } from 'lucide-react';
import { useEffect, useRef, useState, type KeyboardEvent, type ReactNode } from 'react';
import { Link, useParams, useSearchParams } from 'react-router';
import { BadgeChips, MonthCalendar, VerificationBadge } from '@/entities';
import { findLoadedCatalogItem, type CatalogItem } from '@/features/catalog/catalogApi';
import { topicLabels } from '@/features/catalog/topics';
import { addDays, expandRanges } from '@/features/profile/calendar';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { mainChannelOf } from '@/features/profile/mainChannel';
import { languagesText } from '@/features/profile/languages';
import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { freeDays, hasSpecialDays, slotsFor, type DaySlots } from '@/features/profile/slots';
import { personalPriceKeys, personalPricesApi, withMyPrices, type ShownChannel } from '@/features/profile/personalPrices';
import { statsApi } from '@/features/stats/statsApi';
import { priceAmount, priceTerms, statsAreStale, statsDateText, subscribersText, viewsPeriodText, viewsText } from '@/features/profile/stats';
import { ApiError } from '@/shared/api/problem';
import { SaveButton } from '@/features/saved/SaveButton';
import { TrustLine } from '@/features/reviews/TrustLine';
import { toNumber } from '@/shared/api/required';
import type { Order, PriceInfo, PublicBloggerProfile, PublicChannel } from '@/shared/api/types';
import { useSession } from '@/shared/auth';
import { formatWeekdayDayMonth, todayInTashkent } from '@/shared/lib/date';
import { BackLink, Button, EmptyState, ErrorState, FormAlert, Modal, Select, Skeleton } from '@/shared/ui';
import { OfferDialog } from './OfferDialog';
import { OrderDialog } from './OrderDialog';
import { PortfolioGrid } from './PortfolioGrid';
import { hasOverview } from '@/features/profile/overview';
import { ProfileOverview } from './ProfileOverview';
import { ReviewsSection } from './ReviewsSection';
import { formatPrice } from '@/shared/money/formatMoney';
import './public.css';

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** Публичный профиль блогера — то, что видит заказчик. Каждая цифра — с пояснением, откуда она. */
export function BloggerPublicPage() {
  const { profileId = '' } = useParams();
  const session = useSession();
  const queryClient = useQueryClient();
  const [ordering, setOrdering] = useState<{ channel: PublicChannel; price: PriceInfo; day?: string } | null>(null);
  const role = session.status === 'authenticated' ? session.user.role : null;
  const valid = UUID.test(profileId);
  // Блогер тоже может заказать рекламу своего канала у другого блогера — но не у себя (ADR 0023).
  // «Повторить заказ» (ADR 0037): прошлый заказ — в адресе, чтобы ссылка работала и после обновления страницы.
  const [params, setParams] = useSearchParams();
  const repeatId = params.get('repeat') ?? '';
  const repeating = useQuery({
    queryKey: orderKeys.one(repeatId),
    queryFn: () => ordersApi.get(repeatId),
    enabled: UUID.test(repeatId) && (role === 'company' || role === 'blogger'),
    retry: false,
  });
  const mine = useQuery({
    queryKey: personalPriceKeys.mine(profileId),
    queryFn: () => personalPricesApi.mine(profileId),
    enabled: valid && (role === 'company' || role === 'blogger'),
  });
  const [offering, setOffering] = useState(false);
  const own = useQuery({ queryKey: profileKeys.blogger, queryFn: profileApi.ownBlogger, enabled: role === 'blogger' });
  const profile = useQuery({
    queryKey: profileKeys.publicBlogger(profileId),
    queryFn: () => profileApi.publicBlogger(profileId),
    enabled: valid,
    retry: (count, error) => !(error instanceof ApiError && error.status === 404) && count < 2,
  });

  // Профиль открыли — отметка для «посетители профиля» в кабинете блогера (ADR 0028). Свой профиль сервер не считает,
  // загрузку заранее при наведении — тоже: отметка уходит, только когда страница открыта.
  useEffect(() => {
    if (valid) statsApi.recordView(profileId);
  }, [profileId, valid]);

  if (!valid || (profile.error instanceof ApiError && profile.error.status === 404)) {
    return (
      <div className="page public">
        <BackLink to="/catalog" label="Каталог" />
        <EmptyState title="Блогер не найден" description="Профиль удалён или ссылка набрана с ошибкой." />
      </div>
    );
  }

  if (profile.isPending) {
    // Пришли из каталога или с главной — шапка уже известна: показываем её сразу, остальное догружается.
    const preview = findLoadedCatalogItem(queryClient, profileId);
    return (
      <div className="page public" aria-busy="true">
        <BackLink to="/catalog" label="Каталог" />
        {preview ? <PreviewHead item={preview} /> : <Skeleton height={64} />}
        <Skeleton height={220} />
      </div>
    );
  }

  if (profile.isError) {
    return (
      <div className="page public">
        <BackLink to="/catalog" label="Каталог" />
        <ErrorState
          error={profile.error instanceof ApiError ? profile.error : new ApiError('unexpected', 'Не удалось загрузить профиль.')}
          onRetry={() => void profile.refetch()}
        />
      </div>
    );
  }

  const data = profile.data;
  const today = todayInTashkent();
  const upcoming = data.availability.filter((range) => range.to >= today);
  // Компания выбирает аккаунт, а не человека: крупно — основной @аккаунт, имя и фамилия — под ним.
  const shown = withMyPrices(data.channels, mine.data ?? []);
  const mainId = mainChannelOf(data)?.id;
  const main = shown.find((channel) => channel.id === mainId);
  const channels = main ? [main, ...shown.filter((channel) => channel.id !== main.id)] : shown;
  const canOrder = role === 'company' || (role === 'blogger' && own.isSuccess && own.data?.id !== data.id);
  const order = canOrder ? (channel: PublicChannel, price: PriceInfo, day?: string) => setOrdering({ channel, price, ...(day && { day }) }) : undefined;

  const previous = canOrder && repeating.data?.viewerSide === 'company' && repeating.data.bloggerProfileId === data.id ? repeating.data : undefined;
  const again = previous && sameOffer(channels, previous);
  // Тот же формат ещё продаётся — заявка открывается сама; нет — человек выберет другой, а задача подставится.
  const picked = ordering ?? again;
  // Берём цену из свежего списка: персональная могла догрузиться, пока открывали заявку.
  const openedChannel = channels.find((channel) => channel.id === picked?.channel.id);
  const openedPrice = openedChannel?.prices.find((price) => price.format === picked?.price.format);
  const closeOrder = () => {
    setOrdering(null);
    if (repeatId) {
      setParams(
        (current) => {
          const next = new URLSearchParams(current);
          next.delete('repeat');
          return next;
        },
        { replace: true, preventScrollReset: true },
      );
    }
  };

  return (
    <article className="page public">
      <BackLink to="/catalog" label="Каталог" />
      {data.coverUrl && (
        <div className="public__cover">
          <img src={data.coverUrl} alt="" />
        </div>
      )}
      <header className={`public__head${data.avatarUrl ? ' public__head--avatar' : ''}`}>
        {data.avatarUrl && <img className="public__avatar" src={data.avatarUrl} alt={`Фото: ${data.displayName}`} />}
        {main ? (
          <>
            <h1 className="page__title">@{main.handle}</h1>
            <p className="public__main">
              {PLATFORM_LABEL[main.platform]}, {subscribersText(main.stats)}
            </p>
            <p className="public__name">{data.displayName}</p>
          </>
        ) : (
          <h1 className="page__title">{data.displayName}</h1>
        )}
        <p className="public__niche">
          {data.niche}
          {data.city && <span className="public__city">, {data.city}</span>}
        </p>
        {(data.languages ?? []).length > 0 && <p className="public__languages">Контент {languagesText(data.languages ?? [])}</p>}
        {topicLabels(data.topics).length > 0 && (
          <ul className="public__topics" aria-label="Тематики">
            {topicLabels(data.topics).map((label) => (
              <li key={label}>{label}</li>
            ))}
          </ul>
        )}
        <TrustLine trust={data.trust} />
        <BadgeChips badges={data.badges ?? undefined} className="public__badges" />
        {data.hasVerifiedChannel && (
          <p className="public__trust">
            <ShieldCheck size={16} strokeWidth={1.75} aria-hidden="true" />
            Модератор подтвердил, что аккаунты принадлежат этому блогеру
          </p>
        )}
        {data.about && <p className="public__about">{data.about}</p>}
        <div className="row-actions">
          {role === 'company' && (
            <Button variant="secondary" onClick={() => setOffering(true)}>
              Предложить сотрудничество
            </Button>
          )}
          <SaveButton profileId={data.id} name={main ? `@${main.handle}` : data.displayName} withText />
        </div>
      </header>

      {previous && !again && (
        <FormAlert>
          <span>
            Блогер сейчас не продаёт «{formatLabel(previous.platform, previous.format)}» в {PLATFORM_LABEL[previous.platform]}. Выберите другой
            формат — тему и задачу из прошлого заказа подставим.
          </span>
        </FormAlert>
      )}

      <ProfileTabs profile={data}>
        {(tab) => (
          <>
            {tab === 'overview' && <ProfileOverview profile={data} />}
            {tab === 'works' &&
              ((data.portfolio ?? []).length > 0 ? (
                <PortfolioGrid items={data.portfolio ?? []} />
              ) : (
                <p className="public__muted">Блогер пока не добавил работы.</p>
              ))}
            {tab === 'prices' && (
              <>
      <section className="public__section" aria-labelledby="public-channels">
        <h2 id="public-channels">Площадки и цены</h2>
        {session.status === 'anonymous' && (
          <p className="public__muted">
            Чтобы заказать размещение, <Link to={`/login?returnTo=${encodeURIComponent(`/bloggers/${profileId}`)}`}>войдите</Link> или{' '}
            <Link to="/register">зарегистрируйтесь</Link> — как компания или как блогер, который рекламирует свой канал.
          </p>
        )}
        {channels.length === 0 ? (
          <p className="public__muted">Блогер ещё не добавил площадки.</p>
        ) : (
          <ul className="public-channels">
            {channels.map((channel) => (
              <PublicChannelRow
                key={channel.id}
                channel={channel}
                main={channel.id === main?.id && channels.length > 1}
                onOrder={order ? (price) => order(channel, price) : undefined}
              />
            ))}
          </ul>
        )}
      </section>

      <section className="public__section" aria-labelledby="public-dates">
        <h2 id="public-dates">Свободные даты</h2>
        <FreeDates profile={data} channels={channels} hasFree={upcoming.length > 0} today={today} onOrder={order} />
      </section>
              </>
            )}
            {tab === 'reviews' && <ReviewsSection about="blogger" profile={data} />}
          </>
        )}
      </ProfileTabs>

      {offering && <OfferDialog profileId={data.id} name={main ? `@${main.handle}` : data.displayName} onClose={() => setOffering(false)} />}
      {openedChannel && openedPrice && (
        <OrderDialog
          profile={data}
          channel={openedChannel}
          price={openedPrice}
          {...(ordering?.day && { initialDay: ordering.day })}
          previous={previous}
          onClose={closeOrder}
        />
      )}
    </article>
  );
}

/** Площадка и формат прошлого заказа среди того, что блогер продаёт сейчас. @имя могло смениться, поэтому сначала — по id. */
function sameOffer(channels: PublicChannel[], order: Order): { channel: PublicChannel; price: PriceInfo } | undefined {
  const channel =
    channels.find((item) => item.id === order.channelId) ?? channels.find((item) => item.platform === order.platform && item.handle === order.handle);
  const price = channel?.prices.find((item) => item.format === order.format);
  return channel && price ? { channel, price } : undefined;
}

interface PublicChannelRowProps {
  channel: ShownChannel;
  /** Основной аккаунт блогера — показываем меткой, когда площадок несколько. */
  main?: boolean;
  /** Только для компании: заказать размещение по этой цене. */
  onOrder?: ((price: PriceInfo) => void) | undefined;
}

function PublicChannelRow({ channel, main = false, onOrder }: PublicChannelRowProps) {
  const views = viewsText(channel.stats);
  const period = viewsPeriodText(channel.stats);

  return (
    <li className="public-channel">
      <div className="public-channel__who">
        <span className="public-channel__platform">
          {PLATFORM_LABEL[channel.platform]}
          {main && <span className="public-channel__main">основной</span>}
        </span>
        <a className="public-channel__handle" href={channel.url} target="_blank" rel="noopener noreferrer">
          @{channel.handle}
          <ExternalLink size={14} strokeWidth={1.75} aria-hidden="true" />
          <span className="visually-hidden"> (откроется в новой вкладке)</span>
        </a>
        <span className="public__muted">{subscribersText(channel.stats)}</span>
        <span className="public__muted">
          {statsDateText(channel.stats)}
          {statsAreStale(channel.stats) && <span className="public-channel__stale"> · давно не обновлялось</span>}
        </span>
        {!channel.ownershipVerified && <span className="public__muted">Владение аккаунтом ещё не подтверждено</span>}
      </div>

      <div className="public-channel__reach">
        {views ? (
          <>
            <span className="public-channel__views">{views}</span>
            <VerificationBadge level={channel.stats.statsLevel} />
            {period && <span className="public__muted">{period}</span>}
          </>
        ) : (
          <span className="public__muted">Просмотры не указаны</span>
        )}
      </div>

      <div className="public-channel__prices">
        {channel.prices.length === 0 ? (
          <span className="public__muted">Цены не указаны</span>
        ) : (
          <ul className="prices">
            {channel.prices.map((price) => (
              <li key={price.format}>
                <span>{priceTerms(channel.platform, price)}</span>
                <span className="prices__amount">
                  <strong>{priceAmount(price)}</strong>
                  {price.usual && <span className="public__muted">цена для вас, в прайсе {formatPrice(price.usual)}</span>}
                </span>
                {onOrder && (
                  <Button variant="secondary" onClick={() => onOrder(price)} aria-label={`Заказать: ${priceTerms(channel.platform, price)}`}>
                    Заказать
                  </Button>
                )}
              </li>
            ))}
          </ul>
        )}
      </div>
    </li>
  );
}

/**
 * Свободные даты календарём: залитые дни — рабочие. «Места по дням» разворачивает большой календарь, где под каждой датой
 * видно, сколько реклам выбранного формата блогер ещё может взять; щелчок по дню открывает заявку (ADR 0023).
 */
function FreeDates({
  profile,
  channels,
  hasFree,
  today,
  onOrder,
}: {
  profile: PublicBloggerProfile;
  channels: PublicChannel[];
  hasFree: boolean;
  today: string;
  onOrder: ((channel: PublicChannel, price: PriceInfo, day?: string) => void) | undefined;
}) {
  // Открыт ли большой календарь мест, с какого месяца и какой день в нём подсвечен.
  const [expanded, setExpanded] = useState<{ month: string; day?: string } | null>(null);
  // Какой месяц сейчас листнут в маленьком календаре — большой откроется там же.
  const [month, setMonth] = useState(today);
  // Чьи даты показать: у каждой площадки свои (ADR 0033), «all» — дни, когда свободна хоть одна.
  const [which, setWhich] = useState('all');
  if (!hasFree) {
    return <p className="public__muted">Свободных дат пока нет.</p>;
  }
  const shown = channels.find((channel) => channel.id === which);
  // Заявку можно отправить и на сегодня, если блогер отметил его свободным: время выхода обговорят в переписке.
  const free = new Set([...expandRanges(shown ? (shown.availability ?? profile.availability) : profile.availability)].filter((day) => day >= today));
  const nearest = [...free].sort()[0];
  const sellable = channels.some((channel) => channel.prices.length > 0);
  return (
    <>
      {channels.length > 1 && (
        <Select
          label="Чьи даты показать"
          value={which}
          options={[
            { value: 'all', label: 'Все площадки — дни, когда свободна хоть одна' },
            ...channels.map((channel) => ({ value: channel.id, label: `${PLATFORM_LABEL[channel.platform]} @${channel.handle}` })),
          ]}
          onChange={(event) => setWhich(event.target.value)}
        />
      )}
      {nearest ? (
        <p>
          {nearest === today ? 'Свободен сегодня' : `Ближайший свободный день — ${formatWeekdayDayMonth(nearest)}`}.
          {nearest === today ? ' Время выхода рекламы обговорите с блогером в переписке заказа.' : ''}
        </p>
      ) : (
        <p className="public__muted">Свободных дат пока нет.</p>
      )}
      <MonthCalendar
        today={today}
        lastDay={addDays(today, 365)}
        free={free}
        label={shown ? `Свободные даты: ${PLATFORM_LABEL[shown.platform]} @${shown.handle}` : 'Свободные даты блогера'}
        onMonthChange={setMonth}
        {...(sellable && { onPick: (day: string) => setExpanded({ month, day }) })}
      />
      {sellable && (
        <div>
          <Button variant="secondary" onClick={() => setExpanded({ month })}>
            Развернуть: места по дням
          </Button>
        </div>
      )}
      {expanded && (
        <SlotsCalendar
          profile={profile}
          channels={channels}
          {...(shown && { channelId: shown.id })}
          today={today}
          month={expanded.month}
          {...(expanded.day && { highlight: expanded.day })}
          onClose={() => setExpanded(null)}
          onOrder={
            onOrder
              ? (channel, price, day) => {
                  setExpanded(null);
                  onOrder(channel, price, day);
                }
              : undefined
          }
        />
      )}
    </>
  );
}

function SlotsCalendar({
  profile,
  channels,
  channelId,
  today,
  month,
  highlight,
  onClose,
  onOrder,
}: {
  profile: PublicBloggerProfile;
  channels: PublicChannel[];
  /** Площадка, выбранная в маленьком календаре: большой откроется на её первом формате. */
  channelId?: string;
  today: string;
  /** С какого месяца открыть — с того, что был виден в маленьком календаре, или с нажатого дня. */
  month: string;
  /** Нажатый в маленьком календаре день — подсвечен. */
  highlight?: string;
  onClose: () => void;
  onOrder: ((channel: PublicChannel, price: PriceInfo, day: string) => void) | undefined;
}) {
  // Площадка без цены тоже в списке: иначе кажется, что аккаунт пропал. Мест у неё нет — показываем только свободные дни.
  const options = channels.flatMap((channel): { key: string; channel: PublicChannel; price: PriceInfo | null }[] =>
    channel.prices.length > 0
      ? channel.prices.map((price) => ({ key: `${channel.id}:${price.format}`, channel, price }))
      : [{ key: channel.id, channel, price: null }],
  );
  const [key, setKey] = useState((options.find((option) => option.channel.id === channelId) ?? options.find((option) => option.price) ?? options[0])?.key ?? '');
  const chosen = options.find((option) => option.key === key) ?? options[0];
  const price = chosen?.price;
  const slots = chosen && price ? slotsFor(profile, chosen.channel.id, price, today) : new Map<string, DaySlots>();
  const free = new Set(price ? freeDays(slots) : [...expandRanges(chosen?.channel.availability ?? profile.availability)].filter((day) => day >= today));

  return (
    <Modal open wide title="Свободные места по дням" onClose={onClose}>
      <div className="slots-calendar">
        <Select
          label="Площадка и формат"
          value={chosen?.key ?? ''}
          options={options.map((option) => ({
            value: option.key,
            label: `${PLATFORM_LABEL[option.channel.platform]} @${option.channel.handle} · ${
              option.price
                ? `${formatLabel(option.channel.platform, option.price.format)} — до ${toNumber(option.price.dailyLimit) ?? 1} в день${hasSpecialDays(option.price) ? ', в некоторые дни по-другому' : ''}`
                : 'цена не указана'
            }`,
          }))}
          onChange={(event) => setKey(event.target.value)}
        />
        <p className="public__muted">
          {price
            ? `Под датой — сколько реклам этого формата блогер ещё может взять в этот день из своего лимита.${onOrder ? ' Щёлкните по дню со свободными местами, чтобы отправить заявку.' : ''}`
            : 'Блогер не указал цену для этой площадки, поэтому заказать рекламу в ней пока нельзя. Ниже — дни, которые он отметил свободными.'}
        </p>
        {chosen && (
          <MonthCalendar
            today={today}
            lastDay={addDays(today, 365)}
            free={free}
            {...(price && { slots })}
            large
            months={2}
            initialMonth={month}
            {...(highlight && { selected: new Set([highlight]) })}
            label={`${price ? 'Места по дням' : 'Свободные даты'}: ${PLATFORM_LABEL[chosen.channel.platform]} @${chosen.channel.handle}${price ? `, ${formatLabel(chosen.channel.platform, price.format)}` : ''}`}
            {...(onOrder && price && { onPick: (day: string) => onOrder(chosen.channel, price, day) })}
          />
        )}
      </div>
    </Modal>
  );
}

/** Шапка профиля по строке каталога: @аккаунт, площадка и подписчики, имя, тематика и город — до ответа сервера. */
function PreviewHead({ item }: { item: CatalogItem }) {
  return (
    <header className={`public__head${item.avatarUrl ? ' public__head--avatar' : ''}`}>
      {item.avatarUrl && <img className="public__avatar" src={item.avatarUrl} alt={`Фото: ${item.displayName}`} />}
      <h1 className="page__title">@{item.channel.handle}</h1>
      <p className="public__main">
        {PLATFORM_LABEL[item.channel.platform]}, {subscribersText(item.channel)}
      </p>
      <p className="public__name">{item.displayName}</p>
      <p className="public__niche">
        {item.niche}
        {item.city && <span className="public__city">, {item.city}</span>}
      </p>
    </header>
  );
}

type ProfileTab = 'overview' | 'works' | 'prices' | 'reviews';

const TAB_IDS: readonly ProfileTab[] = ['overview', 'works', 'prices', 'reviews'];
const TABS: { id: ProfileTab; label: string }[] = [
  { id: 'overview', label: 'Обзор' },
  { id: 'works', label: 'Работы' },
  { id: 'prices', label: 'Цены и даты' },
  { id: 'reviews', label: 'Отзывы' },
];

const isTab = (value: string | null): value is ProfileTab => TABS.some((tab) => tab.id === value);

/**
 * Вкладки профиля (ADR 0030): шапка всегда сверху, ниже — «Обзор / Работы / Цены и даты / Отзывы».
 * Вкладка в адресе (?tab=prices) — ссылкой можно поделиться. Блогер ничего о себе не рассказал — открываем цены.
 */
function ProfileTabs({ profile, children }: { profile: PublicBloggerProfile; children: (tab: ProfileTab) => ReactNode }) {
  const [params, setParams] = useSearchParams();
  const asked = params.get('tab');
  const tab: ProfileTab = isTab(asked) ? asked : hasOverview(profile) ? 'overview' : 'prices';
  const buttons = useRef<(HTMLButtonElement | null)[]>([]);
  const reviews = toNumber(profile.trust.reviews) ?? 0;
  const works = (profile.portfolio ?? []).length;

  const choose = (next: ProfileTab, focus = false) => {
    setParams(
      (current) => {
        const copy = new URLSearchParams(current);
        copy.set('tab', next);
        return copy;
      },
      { replace: true, preventScrollReset: true },
    );
    if (focus) buttons.current[TABS.findIndex((t) => t.id === next)]?.focus();
  };

  const onKey = (event: KeyboardEvent<HTMLDivElement>) => {
    const index = TAB_IDS.indexOf(tab);
    const step = event.key === 'ArrowRight' ? 1 : event.key === 'ArrowLeft' ? -1 : 0;
    const target =
      event.key === 'Home' ? 0 : event.key === 'End' ? TAB_IDS.length - 1 : step === 0 ? null : (index + step + TAB_IDS.length) % TAB_IDS.length;
    const next = target === null ? undefined : TAB_IDS[target];
    if (!next) return;
    event.preventDefault();
    choose(next, true);
  };

  const count = (id: ProfileTab) => (id === 'works' && works > 0 ? works : id === 'reviews' && reviews > 0 ? reviews : null);

  return (
    <div className="public-tabs">
      <div className="public-tabs__list" role="tablist" aria-label="Разделы профиля" onKeyDown={onKey}>
        {TABS.map((item, index) => (
          <button
            key={item.id}
            ref={(element) => {
              buttons.current[index] = element;
            }}
            type="button"
            role="tab"
            id={`tab-${item.id}`}
            aria-selected={tab === item.id}
            aria-controls={`panel-${item.id}`}
            tabIndex={tab === item.id ? 0 : -1}
            className="public-tabs__tab"
            onClick={() => choose(item.id)}
          >
            {item.label}
            {count(item.id) !== null && <span className="public-tabs__count">{count(item.id)}</span>}
          </button>
        ))}
      </div>
      <div className="public-tabs__panel" role="tabpanel" id={`panel-${tab}`} aria-labelledby={`tab-${tab}`}>
        {children(tab)}
      </div>
    </div>
  );
}
