import { useQuery } from '@tanstack/react-query';
import { ExternalLink } from 'lucide-react';
import { useState } from 'react';
import { Link, useParams } from 'react-router';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { TrustLine } from '@/features/reviews/TrustLine';
import { ApiError } from '@/shared/api/problem';
import { useSession } from '@/shared/auth';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';
import { initials } from '@/shared/lib/format';
import { formatMoney } from '@/shared/money/formatMoney';
import { BackLink, Button, EmptyState, ErrorState, Skeleton } from '@/shared/ui';
import { PitchDialog } from '../offers/PitchDialog';
import { ReviewsSection } from './ReviewsSection';
import './public.css';

const UUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

/** «kofelab.uz», «instagram.com/kofelab» — без https:// и хвостовой косой черты. */
const siteLabel = (url: string) => url.replace(/^https?:\/\/(www\.)?/i, '').replace(/\/$/, '');

/**
 * Страница компании (ADR 0035): по ней блогер решает, брать ли заказ. Сначала — кто это и как рассчитывается
 * (сделки и отзывы блогеров), потом — чем занимается. Телефона здесь нет: он только в заявке.
 */
export function CompanyPublicPage() {
  const { profileId = '' } = useParams();
  const session = useSession();
  const role = session.status === 'authenticated' ? session.user.role : null;
  const isCompany = role === 'company';
  const [pitching, setPitching] = useState(false);
  const valid = UUID.test(profileId);
  const company = useQuery({
    queryKey: profileKeys.publicCompany(profileId),
    queryFn: () => profileApi.publicCompany(profileId),
    enabled: valid,
    retry: (count, error) => !(error instanceof ApiError && error.status === 404) && count < 2,
  });
  const own = useQuery({ queryKey: profileKeys.company, queryFn: profileApi.ownCompany, enabled: isCompany });
  const isOwn = isCompany && own.data?.id === profileId;
  // Открыли по прямой ссылке: своя страница — в кабинет, блогер — к заказам, остальные — на главную.
  const back = isOwn ? (
    <BackLink to="/company" label="Профиль компании" />
  ) : role === 'blogger' ? (
    <BackLink to="/orders" label="Заказы" />
  ) : (
    <BackLink to="/" label="Главная" />
  );

  if (!valid || (company.error instanceof ApiError && company.error.status === 404)) {
    return (
      <div className="page public">
        {back}
        <EmptyState title="Компания не найдена" description="Аккаунт удалён или ссылка набрана с ошибкой." />
      </div>
    );
  }

  if (company.isPending) {
    return (
      <div className="page public" aria-busy="true">
        {back}
        <Skeleton height={96} />
        <Skeleton height={220} />
      </div>
    );
  }

  if (company.isError) {
    return (
      <div className="page public">
        {back}
        <ErrorState
          error={company.error instanceof ApiError ? company.error : new ApiError('unexpected', 'Не удалось загрузить страницу компании.')}
          onRetry={() => void company.refetch()}
        />
      </div>
    );
  }

  const data = company.data;
  return (
    <article className="page public">
      {back}
      {isOwn && (
        <p className="company-page__own">
          Так вашу страницу видят блогеры. Телефон они увидят только в заявке. <Link to="/company">Изменить профиль</Link>
        </p>
      )}
      <header className="public__head company-page__head">
        {data.logoUrl ? (
          <img className="company-page__logo" src={data.logoUrl} alt={`Логотип: ${data.name}`} />
        ) : (
          <span className="company-page__logo company-page__logo--empty" aria-hidden="true">
            {initials(data.name)}
          </span>
        )}
        <h1 className="page__title">{data.name}</h1>
        <p className="public__niche">
          {data.industry}
          {data.city && <>, {data.city}</>}
        </p>
        <TrustLine trust={data.trust} newcomer="Новая на платформе" />
        {role === 'blogger' && (
          <div>
            <Button variant="secondary" onClick={() => setPitching(true)}>
              Предложить рекламу
            </Button>
          </div>
        )}
      </header>
      {pitching && <PitchDialog companyProfileId={data.id} companyName={data.name} onClose={() => setPitching(false)} />}

      <section className="public__section" aria-labelledby="company-about">
        <h2 id="company-about">О компании</h2>
        {data.about ? (
          <p className="public__about company-page__about">{data.about}</p>
        ) : (
          <p className="public__muted">Компания пока не рассказала о себе.</p>
        )}
        <dl className="company-page__facts">
          {data.website && (
            <div>
              <dt>Сайт или соцсеть</dt>
              <dd>
                <a className="company-page__site" href={data.website} target="_blank" rel="noopener noreferrer nofollow">
                  {siteLabel(data.website)}
                  <ExternalLink size={14} strokeWidth={1.75} aria-hidden="true" />
                  <span className="visually-hidden"> (откроется в новой вкладке)</span>
                </a>
              </dd>
            </div>
          )}
          {data.typicalBudget && (
            <div>
              <dt>Обычный бюджет на одну рекламу</dt>
              <dd>
                {formatMoney(data.typicalBudget)} <span className="public__muted">со слов компании</span>
              </dd>
            </div>
          )}
          <div>
            <dt>На платформе</dt>
            <dd>с {monthYearGenitive(data.onPlatformSince)}</dd>
          </div>
        </dl>
      </section>

      <ReviewsSection about="company" profile={data} />
    </article>
  );
}

const MONTHS = ['января', 'февраля', 'марта', 'апреля', 'мая', 'июня', 'июля', 'августа', 'сентября', 'октября', 'ноября', 'декабря'];
const numericMonth = new Intl.DateTimeFormat('en-US', { month: 'numeric', year: 'numeric', timeZone: PLATFORM_TIME_ZONE });

/** «декабря 2026»: Intl без дня даёт только «декабрь 2026 г.», а после «с» нужен родительный падеж. */
function monthYearGenitive(moment: string): string {
  const parts = numericMonth.formatToParts(new Date(moment));
  const value = (type: string) => Number(parts.find((part) => part.type === type)?.value ?? 1);
  return `${MONTHS[value('month') - 1] ?? ''} ${value('year')}`;
}
