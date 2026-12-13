import { useQuery } from '@tanstack/react-query';
import { Check, Circle } from 'lucide-react';
import { Link } from 'react-router';
import { BADGES, LEVELS, PUBLIC_BADGES } from '@/entities';
import { PAGE_SIZE } from '@/features/catalog/catalogFilters';
import { topicLabel } from '@/features/catalog/topics';
import { profileCompleteness } from '@/features/profile/completeness';
import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { statsApi, statsKeys } from '@/features/stats/statsApi';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { BloggerInsights, OwnBloggerProfile } from '@/shared/api/types';
import { formatRating, plural, pluralWord } from '@/shared/lib/format';
import { Card, ErrorState, Skeleton } from '@/shared/ui';
import './cabinet.css';

const VISITORS = { one: 'посетитель', few: 'посетителя', many: 'посетителей' };
const IMPRESSIONS = { one: 'показ', few: 'показа', many: 'показов' };
const DEALS = { one: 'сделка', few: 'сделки', many: 'сделок' };
const REVIEWS = { one: 'отзыв', few: 'отзыва', many: 'отзывов' };

/**
 * Статистика блогера (ADR 0028): интерес к профилю за неделю, место в каталоге, уровень, значки и что добавить в профиль.
 * Каждая цифра — с подписью, что это и за какой период (docs/blogger-info-principles.md).
 */
export function BloggerStatsPage() {
  const profile = useQuery({ queryKey: profileKeys.blogger, queryFn: profileApi.ownBlogger });
  const insights = useQuery({
    queryKey: statsKeys.insights,
    queryFn: ({ signal }) => statsApi.insights(signal),
    enabled: Boolean(profile.data),
    staleTime: 60_000,
  });

  return (
    <div className="page cabinet">
      <div>
        <h1 className="page__title">Статистика</h1>
        <p className="page__lead">Как вас находят заказчики и что поможет получать больше заявок.</p>
      </div>
      {profile.isPending || (profile.data && insights.isPending) ? (
        <>
          <Skeleton height={120} />
          <Skeleton height={220} />
        </>
      ) : profile.isError || insights.isError ? (
        <ErrorState
          error={
            (profile.error ?? insights.error) instanceof ApiError
              ? ((profile.error ?? insights.error) as ApiError)
              : new ApiError('unexpected', 'Не удалось загрузить статистику.')
          }
          onRetry={() => {
            void profile.refetch();
            void insights.refetch();
          }}
        />
      ) : !profile.data || !insights.data ? (
        <Card className="cabinet__section">
          <p className="cabinet__text">
            Статистика появится, когда вы заполните профиль. <Link to="/blogger">Заполнить профиль</Link>
          </p>
        </Card>
      ) : (
        <>
          <Interest insights={insights.data} />
          <Place insights={insights.data} />
          <Level insights={insights.data} />
          <Badges insights={insights.data} />
          <Completeness profile={profile.data} />
        </>
      )}
    </div>
  );
}

function Interest({ insights }: { insights: BloggerInsights }) {
  const days = toNumber(insights.periodDays) ?? 7;
  const visitors = toNumber(insights.profileVisitors) ?? 0;
  const shown = toNumber(insights.searchImpressions) ?? 0;
  return (
    <Card className="cabinet__section" role="region" aria-labelledby="stats-interest">
      <h2 id="stats-interest">Интерес к профилю за {days} дней</h2>
      {insights.countersAvailable ? (
        <dl className="stats-numbers">
          <div>
            <dt>{pluralWord(visitors, VISITORS)} профиля</dt>
            <dd className="stats-numbers__value">{visitors}</dd>
            <dd className="cabinet__text">Разные люди, которые открыли ваш профиль. Вы сами не считаетесь.</dd>
          </div>
          <div>
            <dt>{pluralWord(shown, IMPRESSIONS)} в поиске</dt>
            <dd className="stats-numbers__value">{shown}</dd>
            <dd className="cabinet__text">Сколько раз ваша строка была на открытой странице каталога.</dd>
          </div>
        </dl>
      ) : (
        <p className="cabinet__text">Цифры временно недоступны — загляните чуть позже.</p>
      )}
    </Card>
  );
}

function Place({ insights }: { insights: BloggerInsights }) {
  const place = insights.place;
  return (
    <Card className="cabinet__section" role="region" aria-labelledby="stats-place">
      <h2 id="stats-place">Место в каталоге</h2>
      {place ? (
        <>
          <p className="stats-place">
            <strong>{toNumber(place.place)}-е</strong> из {toNumber(place.total)} — {PLATFORM_LABEL[place.platform]},{' '}
            {formatLabel(place.platform, place.format).toLowerCase()}
          </p>
          <p className="cabinet__text">
            Это {Math.ceil((toNumber(place.place) ?? 1) / PAGE_SIZE)}-я страница каталога при обычном порядке «Сначала проверенные»
            (по {PAGE_SIZE} на странице).
          </p>
          {place.topic && place.topicPlace !== null && (
            <p className="cabinet__text">
              В тематике «{topicLabel(place.topic)}»: <strong>{toNumber(place.topicPlace)}-е</strong> из {toNumber(place.topicTotal)}.
            </p>
          )}
          <p className="cabinet__text">
            Выше поднимают: подтверждённый аккаунт, завершённые сделки и цифры охвата, проверенные по скриншотам или сделкам.
          </p>
        </>
      ) : (
        <p className="cabinet__text">
          Вас пока нет в каталоге: нужна площадка с ценой хотя бы одного формата.{' '}
          <Link to="/blogger/channels">Добавить площадку и цену</Link>
        </p>
      )}
    </Card>
  );
}

function Level({ insights }: { insights: BloggerInsights }) {
  const level = insights.level;
  const code = level.code ?? 'newcomer';
  const deals = toNumber(level.completedDeals) ?? 0;
  const reviews = toNumber(level.reviews) ?? 0;
  const rating = toNumber(level.rating);
  const left = toNumber(level.dealsToNext) ?? 0;
  const goal = deals + left;
  return (
    <Card className="cabinet__section" role="region" aria-labelledby="stats-level">
      <h2 id="stats-level">Уровень: {LEVELS[code].label}</h2>
      <p className="cabinet__text">
        {plural(deals, DEALS)} через сайт
        {rating !== null ? `, рейтинг ${formatRating(rating)} по ${plural(reviews, REVIEWS)}` : ', отзывов пока нет'}.
      </p>
      {level.next ? (
        <>
          <progress className="stats-progress" max={Math.max(goal, 1)} value={deals} aria-label={`До уровня «${LEVELS[level.next].label}»`} />
          <p className="cabinet__text">
            До уровня «{LEVELS[level.next].label}»: {left > 0 ? `ещё ${plural(left, DEALS)}` : 'сделок уже хватает'}
            {level.ratingForNext !== null &&
              `, рейтинг от ${formatRating(toNumber(level.ratingForNext) ?? 0)} по ${toNumber(level.reviewsForNext) ?? 0} и больше отзывам`}
            .
          </p>
        </>
      ) : (
        <p className="cabinet__text">Это высший уровень. {LEVELS[code].rule}</p>
      )}
    </Card>
  );
}

function Badges({ insights }: { insights: BloggerInsights }) {
  return (
    <Card className="cabinet__section" role="region" aria-labelledby="stats-badges">
      <h2 id="stats-badges">Значки</h2>
      <p className="cabinet__text">«Надёжный» и «Быстро отвечает» заказчики видят в каталоге и в вашем профиле.</p>
      <ul className="stats-badges">
        {insights.badges.map((badge) => {
          const progress = toNumber(badge.progress);
          const goal = toNumber(badge.goal);
          return (
            <li key={badge.code} className="stats-badge" data-earned={badge.earned || undefined}>
              <span className="stats-badge__icon" aria-hidden="true">
                {badge.earned ? <Check size={16} strokeWidth={2.25} /> : <Circle size={16} strokeWidth={1.75} />}
              </span>
              <span>
                <strong>{BADGES[badge.code].label}</strong>
                {PUBLIC_BADGES.includes(badge.code) && <span className="stats-badge__public"> · видят заказчики</span>}
                <span className="stats-badge__rule">{BADGES[badge.code].rule}</span>
                {!badge.earned && progress !== null && goal !== null && (
                  <span className="stats-badge__rule">
                    Сейчас {progress} из {goal}
                  </span>
                )}
                <span className="visually-hidden">{badge.earned ? 'Получен' : 'Ещё не получен'}</span>
              </span>
            </li>
          );
        })}
      </ul>
    </Card>
  );
}

function Completeness({ profile }: { profile: OwnBloggerProfile }) {
  const { percent, items } = profileCompleteness(profile);
  const missing = items.filter((item) => !item.done);
  return (
    <Card className="cabinet__section" role="region" aria-labelledby="stats-complete">
      <h2 id="stats-complete">Профиль заполнен на {percent}%</h2>
      <progress className="stats-progress" max={100} value={percent} aria-label="Заполненность профиля" />
      {missing.length === 0 ? (
        <p className="cabinet__text">Всё заполнено — заказчик видит о вас всё, что нужно для выбора.</p>
      ) : (
        <ul className="stats-todo">
          {missing.map((item) => (
            <li key={item.key}>
              <Link to={item.to}>{item.label}</Link>
              <span className="cabinet__text"> — {item.why}</span>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}
