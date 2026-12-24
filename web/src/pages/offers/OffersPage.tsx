import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router';
import { offerKeys, offersApi } from '@/features/offers/offersApi';
import { bloggerName, isOpen, kindLabel, offerDay, offerStatus } from '@/features/offers/offerText';
import { TrustLine } from '@/features/reviews/TrustLine';
import { ApiError } from '@/shared/api/problem';
import type { Offer } from '@/shared/api/types';
import { useSession } from '@/shared/auth';
import { formatMoney } from '@/shared/money/formatMoney';
import { EmptyState, ErrorState, Skeleton, useBackState } from '@/shared/ui';
import '../orders/orders.css';
import '../tasks/tasks.css';

/** «Предложения»: блогеру — что ему предлагают, компании — что она отправила (ADR 0039). */
export function OffersPage() {
  const session = useSession();
  const company = session.status === 'authenticated' && session.user.role === 'company';
  const offers = useQuery({ queryKey: offerKeys.list, queryFn: offersApi.list });
  const open = (offers.data ?? []).filter(isOpen);
  const done = (offers.data ?? []).filter((offer) => !isOpen(offer));

  return (
    <div className="page tasks">
      <header>
        <h1 className="page__title">Предложения</h1>
        <p className="page__lead">
          {company
            ? 'Амбассадорство, интеграция в видео или баннер — то, чего нет в прайсе блогера.'
            : 'Компании предлагают амбассадорство, интеграцию в видео или баннер. Телефон вы увидите, если ответите «Интересно».'}
        </p>
      </header>
      {offers.isPending && (
        <div className="tasks__list" aria-hidden="true">
          <Skeleton height={104} />
          <Skeleton height={104} />
        </div>
      )}
      {offers.isError && (
        <ErrorState
          error={offers.error instanceof ApiError ? offers.error : new ApiError('unexpected', 'Не удалось загрузить предложения.')}
          onRetry={() => void offers.refetch()}
        />
      )}
      {offers.isSuccess && offers.data.length === 0 && (
        <EmptyState
          title="Предложений пока нет"
          description={
            company
              ? 'Откройте профиль блогера и нажмите «Предложить сотрудничество».'
              : 'Когда компания захочет работать с вами дольше одного поста, её предложение появится здесь. Чем полнее профиль, тем проще вас выбрать.'
          }
          action={
            <Link className="btn btn--primary" to={company ? '/catalog' : '/blogger'}>
              <span className="btn__label">{company ? 'К каталогу' : 'Открыть профиль'}</span>
            </Link>
          }
        />
      )}
      {open.length > 0 && <Group title="Открытые" offers={open} />}
      {done.length > 0 && <Group title="Закрытые" offers={done} />}
    </div>
  );
}

function Group({ title, offers }: { title: string; offers: Offer[] }) {
  return (
    <section className="tasks__group" aria-label={title}>
      <h2>{title}</h2>
      <ul className="tasks__list">
        {offers.map((offer) => (
          <OfferRow key={offer.id} offer={offer} />
        ))}
      </ul>
    </section>
  );
}

function OfferRow({ offer }: { offer: Offer }) {
  const back = useBackState('Предложения');
  const status = offerStatus(offer);
  const blogger = offer.viewerSide === 'blogger';
  return (
    <li>
      <Link className="task-row" to={`/offers/${offer.id}`} state={back}>
        <span className="task-row__main">
          <strong className="task-row__title">{offer.title}</strong>
          <span className="task-row__where">{kindLabel(offer.kind)}</span>
          <span className="task-row__company">
            {blogger ? offer.company.name : bloggerName(offer)}
            {blogger && <TrustLine trust={offer.company.trust} newcomer="Новая на платформе" />}
          </span>
        </span>
        {offer.budget && (
          <span className="task-row__money">
            <strong>{formatMoney(offer.budget)}</strong>
            <span>бюджет</span>
          </span>
        )}
        <span className="task-row__foot">
          <span className={`order-status order-status--${status.tone}`}>{status.label}</span>
          <span>{offer.state === 'sent' ? `Ответ до ${offerDay(offer.respondBy)}` : `Отправлено ${offerDay(offer.createdAt)}`}</span>
        </span>
      </Link>
    </li>
  );
}
