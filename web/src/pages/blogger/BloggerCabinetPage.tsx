import { useMutation, useQuery } from '@tanstack/react-query';
import { AtSign, ExternalLink, TrendingUp, UserRoundPen } from 'lucide-react';
import type { ReactNode } from 'react';
import { Link } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { profileCompleteness } from '@/features/profile/completeness';
import { mainChannelOf } from '@/features/profile/mainChannel';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { ApiError } from '@/shared/api/problem';
import type { Market, OwnBloggerProfile } from '@/shared/api/types';
import { TwoFactorNudge } from '@/pages/cabinet/TwoFactorNudge';
import { Button, Card, EmptyState, ErrorState, Skeleton, useBackState, useToast } from '@/shared/ui';
import { CalendarSection } from './CalendarSection';
import { ChannelsSection } from './ChannelsSection';
import { MediaSection } from './MediaSection';
import { PortfolioSection } from './PortfolioSection';
import { ProfileForm } from './ProfileForm';
import { useProfileCache } from './useProfileCache';
import './cabinet.css';

/** Профиль и справочник рынка — общие для всех разделов кабинета блогера; пока грузятся — заглушка. */
function BloggerFrame({ children }: { children: (profile: OwnBloggerProfile | null, market: Market) => ReactNode }) {
  const profile = useQuery({ queryKey: profileKeys.blogger, queryFn: profileApi.ownBlogger });
  const market = useQuery({ queryKey: profileKeys.market, queryFn: profileApi.market, staleTime: Infinity });

  if (profile.isPending || market.isPending) {
    return (
      <div className="page cabinet">
        <Skeleton height={48} />
        <Skeleton height={260} />
      </div>
    );
  }

  if (profile.isError || market.isError) {
    const error = profile.error ?? market.error;
    return (
      <div className="page cabinet">
        <ErrorState
          error={error instanceof ApiError ? error : new ApiError('unexpected', 'Не удалось загрузить профиль.')}
          onRetry={() => {
            void profile.refetch();
            void market.refetch();
          }}
        />
      </div>
    );
  }

  return children(profile.data, market.data);
}

/** Без анкеты площадки и даты добавить нельзя — ведём в «Профиль». */
function NeedsProfile() {
  return (
    <EmptyState
      icon={<UserRoundPen size={22} strokeWidth={1.75} />}
      title="Сначала заполните профиль"
      description="Имя и тематика — минимум, чтобы добавить площадки, цены и свободные даты."
      action={
        <Link className="btn btn--primary" to="/blogger">
          <span className="btn__label">Заполнить профиль</span>
        </Link>
      }
    />
  );
}

/** Профиль блогера: анкета и фото. Порядок разделов — как заполняют: анкета → площадки → даты. */
export function BloggerCabinetPage() {
  const back = useBackState('Кабинет');
  return (
    <BloggerFrame>
      {(data) => (
        <div className="page cabinet">
          <div className="cabinet__head">
            <div>
              <h1 className="page__title">{data ? data.displayName : 'Профиль блогера'}</h1>
              <p className="page__lead">
                {data
                  ? 'Имя и описание видны в вашем профиле. В каталоге и заказах вас знают по аккаунту площадки.'
                  : 'Начните с анкеты: имя и тематика. Потом добавите площадки, цены и свободные даты.'}
              </p>
            </div>
            {data && (
              <Link className="btn btn--secondary" to={`/bloggers/${data.id}`} state={back}>
                <ExternalLink size={16} strokeWidth={1.75} aria-hidden="true" />
                <span className="btn__label">Как видят заказчики</span>
              </Link>
            )}
          </div>
          {data && <MainAccountHint profile={data} />}
          {data && <CompletenessHint profile={data} />}
          <ProfileForm profile={data} />
          {data && <MediaSection profile={data} />}
          {data && <PortfolioSection />}
          <TwoFactorNudge />
        </div>
      )}
    </BloggerFrame>
  );
}

export function BloggerChannelsPage() {
  return (
    <BloggerFrame>
      {(data, market) => (
        <div className="page cabinet">
          <div>
            <h1 className="page__title">Площадки и цены</h1>
            <p className="page__lead">Аккаунты, где вы размещаете рекламу, охваты и цены по форматам.</p>
          </div>
          {data ? (
            <>
              {data.channels.length > 1 && <MainAccount profile={data} />}
              <ChannelsSection profile={data} market={market} />
            </>
          ) : (
            <NeedsProfile />
          )}
        </div>
      )}
    </BloggerFrame>
  );
}

export function BloggerCalendarPage() {
  return (
    <BloggerFrame>
      {(data) => (
        <div className="page cabinet">
          <div>
            <h1 className="page__title">Свободные даты</h1>
            <p className="page__lead">Заказчик выберет день выхода рекламы только из отмеченных.</p>
          </div>
          {data ? <CalendarSection profile={data} /> : <NeedsProfile />}
        </div>
      )}
    </BloggerFrame>
  );
}

/** Площадок несколько, а основной ещё не выбран сознательно — напоминаем в профиле. */
function needsMainAccount(profile: OwnBloggerProfile): boolean {
  return profile.channels.length > 1 && !profile.primaryChannelChosen;
}

function MainAccountHint({ profile }: { profile: OwnBloggerProfile }) {
  if (!needsMainAccount(profile)) return null;
  const current = mainChannelOf(profile);
  return (
    <aside className="cabinet-hint" aria-labelledby="main-account-hint">
      <AtSign className="cabinet-hint__icon" size={20} strokeWidth={1.75} aria-hidden="true" />
      <div className="cabinet-hint__body">
        <h2 id="main-account-hint" className="cabinet-hint__title">
          Выберите, какой аккаунт видят компании
        </h2>
        <p className="cabinet__text">
          У вас несколько площадок. Основной аккаунт стоит первым в вашем профиле, в переписке и отзывах.
          {current && ` Пока мы взяли @${current.handle}.`}
        </p>
      </div>
      <Link className="btn btn--secondary" to="/blogger/channels">
        <span className="btn__label">Выбрать аккаунт</span>
      </Link>
    </aside>
  );
}

/** Профиль заполнен не полностью — короткая подсказка со ссылкой на «Статистику», где видно, что добавить (ADR 0028). */
function CompletenessHint({ profile }: { profile: OwnBloggerProfile }) {
  const { percent, items } = profileCompleteness(profile);
  if (percent >= 100) return null;
  const next = items.find((item) => !item.done);
  return (
    <aside className="cabinet-hint" aria-labelledby="complete-hint">
      <TrendingUp className="cabinet-hint__icon" size={20} strokeWidth={1.75} aria-hidden="true" />
      <div className="cabinet-hint__body">
        <h2 id="complete-hint" className="cabinet-hint__title">
          Профиль заполнен на {percent}%
        </h2>
        {next && (
          <p className="cabinet__text">
            Дальше: {next.label.toLowerCase()} — {next.why.charAt(0).toLowerCase() + next.why.slice(1)}
          </p>
        )}
      </div>
      <Link className="btn btn--secondary" to="/blogger/stats">
        <span className="btn__label">Что добавить</span>
      </Link>
    </aside>
  );
}

/** Основной аккаунт: под ним блогер виден в шапке, профиле, переписке и отзывах. */
function MainAccount({ profile }: { profile: OwnBloggerProfile }) {
  const toast = useToast();
  const cache = useProfileCache();
  const current = mainChannelOf(profile);
  const choose = useMutation({
    mutationFn: profileApi.setPrimaryChannel,
    onSuccess: (saved) => {
      cache.setProfile(saved);
      toast.show('Основной аккаунт выбран.', 'success');
    },
    onError: (error) => toast.show(describeError(error), 'error'),
  });

  return (
    <Card className="cabinet__section" aria-labelledby="main-account-title">
      <div>
        <h2 id="main-account-title">Основной аккаунт</h2>
        <p className="cabinet__text">
          Его компании видят первым в вашем профиле, а ещё в переписке и отзывах. В каталоге и в заказе показан
          аккаунт, на котором выйдет реклама.
        </p>
        {needsMainAccount(profile) && current && (
          <p className="main-account__auto">
            Вы ещё не выбирали, поэтому пока основным считается @{current.handle}.
          </p>
        )}
      </div>
      <fieldset className="main-account" disabled={choose.isPending}>
        <legend className="visually-hidden">Основной аккаунт</legend>
        {profile.channels.map((channel) => (
          <label key={channel.id} className="main-account__option">
            <input
              type="radio"
              name="main-account"
              checked={current?.id === channel.id}
              onChange={() => choose.mutate(channel.id)}
            />
            <span className="main-account__handle">@{channel.handle}</span>
            <span className="main-account__platform">{PLATFORM_LABEL[channel.platform]}</span>
          </label>
        ))}
      </fieldset>
      {needsMainAccount(profile) && current && (
        <Button variant="secondary" className="main-account__keep" onClick={() => choose.mutate(current.id)} loading={choose.isPending}>
          Оставить @{current.handle}
        </Button>
      )}
    </Card>
  );
}
