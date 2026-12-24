import { useQuery } from '@tanstack/react-query';
import { useId, useState } from 'react';
import { Link } from 'react-router';
import { responseTimeText } from '@/entities';
import { catalogApi, catalogKeys, type CatalogItem } from '@/features/catalog/catalogApi';
import type { CatalogApiQuery } from '@/features/catalog/catalogFilters';
import { topicLabel, topicLabels } from '@/features/catalog/topics';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { ProfileLink } from '@/features/profile/ProfileLink';
import { subscribersText } from '@/features/profile/stats';
import { HOME_STATS_STALE_MS, statsApi, statsKeys } from '@/features/stats/statsApi';
import { toNumber } from '@/shared/api/required';
import type { BloggerHighlight, HomeStats, TopicCode } from '@/shared/api/types';
import { formatDayMonthShort } from '@/shared/lib/date';
import { formatCompact, initials, plural, compactWord, pluralWord } from '@/shared/lib/format';
import { formatMoneyCompact } from '@/shared/money/formatMoney';
import { useBackState } from '@/shared/ui';

const DEALS = { one: 'сделка', few: 'сделки', many: 'сделок' };
const BLOGGERS = { one: 'блогер', few: 'блогера', many: 'блогеров' };
const DEALS_DONE = { one: 'завершённая сделка', few: 'завершённые сделки', many: 'завершённых сделок' };
const REQUESTS = { one: 'заявке', few: 'заявкам', many: 'заявкам' };

/** Подборки и цифры главной пересчитываются раз в час — один запрос на всю страницу (ADR 0028). */
function useHomeStats() {
  return useQuery({ queryKey: statsKeys.home, queryFn: ({ signal }) => statsApi.home(signal), staleTime: HOME_STATS_STALE_MS });
}

/** Цифры площадки под первым экраном. Нулевые не показываем: «0 сделок» ничего не говорит заказчику. */
export function SiteCounters() {
  const stats = useHomeStats();
  if (!stats.data) return null;
  const { bloggers, completedDeals, earnedOnline } = stats.data.counters;
  const items = [
    { value: formatCompact(toNumber(bloggers) ?? 0, 0), label: `${compactWord(toNumber(bloggers) ?? 0, BLOGGERS)} в каталоге`, show: (toNumber(bloggers) ?? 0) > 0 },
    { value: formatCompact(toNumber(completedDeals) ?? 0, 0), label: compactWord(toNumber(completedDeals) ?? 0, DEALS_DONE), show: (toNumber(completedDeals) ?? 0) > 0 },
    { value: formatMoneyCompact(earnedOnline), label: 'оплачено блогерам через сайт за завершённые сделки', show: earnedOnline.amount !== '0' },
  ].filter((item) => item.show);
  if (items.length === 0) return null;

  return (
    <section className="home-counters" aria-label="Площадка в цифрах">
      <ul>
        {items.map((item) => (
          <li key={item.label}>
            <strong>{item.value}</strong>
            <span>{item.label}</span>
          </li>
        ))}
      </ul>
    </section>
  );
}

/** «Чаще всего ищут» — тематики, которые выбирали в фильтре каталога за неделю. */
export function PopularTopics({ linkFor }: { linkFor: (topic: TopicCode) => string }) {
  const stats = useHomeStats();
  const topics = stats.data?.popularTopics ?? [];
  if (topics.length === 0) return null;
  return (
    <p className="home-popular">
      <span>Чаще всего ищут за {toNumber(stats.data?.popularPeriodDays) ?? 7} дней:</span>
      {topics.map((item) => (
        <Link key={item.topic} className="home-popular__link" to={linkFor(item.topic)}>
          {topicLabel(item.topic)}
        </Link>
      ))}
    </p>
  );
}

type Tab = 'leaders' | 'fast' | 'free' | 'newcomers';

interface Card {
  blogger: BloggerHighlight;
  /** Главная цифра карточки с периодом: «9 сделок за 30 дней». */
  metric: string;
}

/**
 * Подборки на главной в одном блоке с вкладками — чтобы не перегружать страницу:
 * лидеры месяца (с выбором тематики), быстро отвечают, свободны на неделе, новые. Пустые вкладки не показываем.
 */
export function Picks({ freeWeek }: { freeWeek: { from: string; to: string } }) {
  const stats = useHomeStats();
  const freeQuery: CatalogApiQuery = { platform: 'telegram', freeFrom: freeWeek.from, freeTo: freeWeek.to, pageSize: '4' };
  const free = useQuery({
    queryKey: catalogKeys.search(freeQuery),
    queryFn: ({ signal }) => catalogApi.search(freeQuery, signal),
    staleTime: 60_000,
  });
  const [chosen, setChosen] = useState<Tab | null>(null);
  const [topic, setTopic] = useState<TopicCode | null>(null);
  const tabsId = useId();
  const back = useBackState('Главная');

  const data = stats.data;
  const tabs = buildTabs(data, free.data?.items ?? [], topic);
  if (tabs.length === 0) return null;
  const active = tabs.find((tab) => tab.key === chosen) ?? tabs[0];
  if (!active) return null;

  return (
    <section className="home-row" aria-labelledby="picks-title">
      <h2 id="picks-title" className="home-row__title">
        Подборки
      </h2>
      <div className="home-picks">
        <div className="home-picks__tabs" role="tablist" aria-label="Подборки блогеров">
          {tabs.map((tab) => (
            <button
              key={tab.key}
              type="button"
              role="tab"
              id={`${tabsId}-${tab.key}`}
              aria-selected={tab.key === active.key}
              aria-controls={`${tabsId}-panel`}
              className="home-picks__tab"
              onClick={() => setChosen(tab.key)}
            >
              {tab.label}
            </button>
          ))}
        </div>
        <div role="tabpanel" id={`${tabsId}-panel`} aria-labelledby={`${tabsId}-${active.key}`} className="home-picks__panel">
          <p className="home-picks__note">{active.note}</p>
          {active.key === 'leaders' && data && data.topicLeaders.length > 0 && (
            <div className="home-picks__topics" role="group" aria-label="Тематика лидеров">
              <button type="button" className="home-picks__topic" aria-pressed={topic === null} onClick={() => setTopic(null)}>
                Все тематики
              </button>
              {data.topicLeaders.map((group) => (
                <button
                  key={group.topic}
                  type="button"
                  className="home-picks__topic"
                  aria-pressed={topic === group.topic}
                  onClick={() => setTopic(group.topic)}
                >
                  {topicLabel(group.topic)}
                </button>
              ))}
            </div>
          )}
          <ul className="home-picks__list">
            {active.cards.map((card) => (
              <li key={card.blogger.profileId}>
                <HighlightCard card={card} back={back} />
              </li>
            ))}
          </ul>
        </div>
      </div>
    </section>
  );
}

function buildTabs(
  data: HomeStats | undefined,
  free: readonly CatalogItem[],
  topic: TopicCode | null,
): { key: Tab; label: string; note: string; cards: Card[] }[] {
  const tabs: { key: Tab; label: string; note: string; cards: Card[] }[] = [];
  if (data) {
    const period = toNumber(data.leadersPeriodDays) ?? 30;
    const leaders = topic ? (data.topicLeaders.find((group) => group.topic === topic)?.leaders ?? []) : data.leaders;
    if (data.leaders.length > 0) {
      tabs.push({
        key: 'leaders',
        label: 'Лидеры месяца',
        note: `Больше всего завершённых сделок за ${period} дней.`,
        cards: leaders.map((leader) => ({ blogger: leader.blogger, metric: `${plural(toNumber(leader.deals) ?? 0, DEALS)} за ${period} дней` })),
      });
    }

    const responsePeriod = toNumber(data.responsePeriodDays) ?? 90;
    if (data.fastResponders.length > 0) {
      tabs.push({
        key: 'fast',
        label: 'Быстро отвечают',
        note: `Обычное время ответа на заявку — по заявкам за ${responsePeriod} дней.`,
        cards: data.fastResponders.map((item) => ({
          blogger: item.blogger,
          metric: `Отвечает за ${responseTimeText(toNumber(item.medianMinutes) ?? 0)}, по ${toNumber(item.answered) ?? 0} ${pluralWord(toNumber(item.answered) ?? 0, REQUESTS)}`,
        })),
      });
    }
  }

  if (free.length > 0) {
    tabs.push({
      key: 'free',
      label: 'Свободны на неделе',
      note: 'Есть свободный день в ближайшие 7 дней. Telegram, пост.',
      cards: free.map((item) => ({
        blogger: {
          profileId: item.profileId,
          handle: item.channel.handle,
          platform: item.channel.platform,
          subscribers: item.channel.subscribers,
          topics: item.topics,
          city: item.city,
          avatarUrl: item.avatarUrl ?? null,
        },
        metric: item.nextFreeDate ? `Свободен с ${formatDayMonthShort(item.nextFreeDate)}` : 'Есть свободные дни',
      })),
    });
  }

  if (data && data.newcomers.length > 0) {
    tabs.push({
      key: 'newcomers',
      label: 'Новые',
      note: `Пришли на сайт за последние ${toNumber(data.newcomersPeriodDays) ?? 30} дней.`,
      cards: data.newcomers.map((item) => ({ blogger: item.blogger, metric: `На сайте с ${formatDayMonthShort(item.joinedOn)}` })),
    });
  }

  return tabs;
}

function HighlightCard({ card, back }: { card: Card; back: ReturnType<typeof useBackState> }) {
  const { blogger } = card;
  const topics = topicLabels(blogger.topics).slice(0, 2);
  return (
    <ProfileLink className="highlight-card" profileId={blogger.profileId} state={back} aria-label={`Профиль: @${blogger.handle}`}>
      <span className="highlight-card__avatar" aria-hidden="true">
        {blogger.avatarUrl ? <img src={blogger.avatarUrl} alt="" loading="lazy" /> : initials(blogger.handle)}
      </span>
      <span className="highlight-card__body">
        <span className="highlight-card__handle">@{blogger.handle}</span>
        <span className="highlight-card__meta">
          {PLATFORM_LABEL[blogger.platform]}, {subscribersText(blogger)}
        </span>
        {topics.length > 0 && <span className="highlight-card__meta">{topics.join(', ')}</span>}
        <strong className="highlight-card__metric">{card.metric}</strong>
      </span>
    </ProfileLink>
  );
}
