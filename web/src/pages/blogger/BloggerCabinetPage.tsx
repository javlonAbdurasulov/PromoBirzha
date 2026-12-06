import { useQuery } from '@tanstack/react-query';
import { ExternalLink } from 'lucide-react';
import { Link } from 'react-router';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { ApiError } from '@/shared/api/problem';
import { TwoFactorNudge } from '@/pages/cabinet/TwoFactorNudge';
import { ErrorState, Skeleton } from '@/shared/ui';
import { CalendarSection } from './CalendarSection';
import { ChannelsSection } from './ChannelsSection';
import { MediaSection } from './MediaSection';
import { ProfileForm } from './ProfileForm';
import './cabinet.css';

/**
 * Кабинет блогера: анкета → площадки с ценами → свободные даты. Порядок — как заполняют:
 * без анкеты площадки добавить нельзя, без площадок нечего продавать.
 */
export function BloggerCabinetPage() {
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

  const data = profile.data;

  return (
    <div className="page cabinet">
      <div className="cabinet__head">
        <div>
          <h1 className="page__title">{data ? data.displayName : 'Профиль блогера'}</h1>
          <p className="page__lead">
            {data
              ? 'Так вас видят заказчики: площадки, охваты, цены и свободные даты.'
              : 'Начните с анкеты: имя и тематика. Потом добавите площадки, цены и свободные даты.'}
          </p>
        </div>
        {data && (
          <Link className="btn btn--secondary" to={`/bloggers/${data.id}`}>
            <ExternalLink size={16} strokeWidth={1.75} aria-hidden="true" />
            <span className="btn__label">Как видят заказчики</span>
          </Link>
        )}
      </div>

      <ProfileForm profile={data} />
      {data && <MediaSection profile={data} />}
      {data && <ChannelsSection profile={data} market={market.data} />}
      {data && <CalendarSection profile={data} />}
      <TwoFactorNudge />
    </div>
  );
}
