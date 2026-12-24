import { useQuery } from '@tanstack/react-query';
import { Fragment, useState, type ReactNode } from 'react';
import { Link } from 'react-router';
import { offerKeys, offersApi } from '@/features/offers/offersApi';
import { bloggerName, isOpen, kindLabel, offerDay, offerStatus } from '@/features/offers/offerText';
import { pitchesApi, pitchKeys } from '@/features/offers/pitchesApi';
import { pitchStatus, pitchWhere } from '@/features/offers/pitchText';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { TrustLine } from '@/features/reviews/TrustLine';
import { ApiError } from '@/shared/api/problem';
import type { Offer, Pitch } from '@/shared/api/types';
import { useSession } from '@/shared/auth';
import { plural } from '@/shared/lib/format';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, EmptyState, ErrorState, Skeleton, useBackState } from '@/shared/ui';
import { PitchDialog } from './PitchDialog';
import '../orders/orders.css';
import '../tasks/tasks.css';
import './offers.css';

type Item = { id: string; createdAt: string; open: boolean; mine: boolean; row: ReactNode };

/**
 * «Предложения» в обе стороны: компания зовёт блогера (ADR 0039), блогер предлагает компании рекламу со своей ценой (ADR 0040).
 * Один список, сверху — где ждут ответа смотрящего: это важнее, чем кто написал первым.
 */
export function OffersPage() {
  const session = useSession();
  const company = session.status === 'authenticated' && session.user.role === 'company';
  const offers = useQuery({ queryKey: offerKeys.list, queryFn: offersApi.list });
  const pitches = useQuery({ queryKey: pitchKeys.list, queryFn: pitchesApi.list });
  const failed = offers.error ?? pitches.error;
  const ready = offers.isSuccess && pitches.isSuccess;
  const items: Item[] = [
    ...(offers.data ?? []).map((offer) => ({ id: offer.id, createdAt: offer.createdAt, open: isOpen(offer), mine: offerStatus(offer).tone === 'mine', row: <OfferRow offer={offer} /> })),
    ...(pitches.data ?? []).map((pitch) => ({ id: pitch.id, createdAt: pitch.createdAt, open: pitch.state === 'open', mine: pitch.myTurn, row: <PitchRow pitch={pitch} /> })),
  ].sort((a, b) => Number(b.mine) - Number(a.mine) || b.createdAt.localeCompare(a.createdAt));

  return (
    <div className="page tasks">
      <header>
        <h1 className="page__title">Предложения</h1>
        <p className="page__lead">
          {company
            ? 'Блогеры предлагают вам рекламу со своей ценой, а вы им — амбассадорство, интеграцию в видео или баннер.'
            : 'Компании зовут вас в амбассадоры, в видео или на баннер. А вы можете сами предложить компании рекламу и назвать цену.'}
        </p>
      </header>
      {!ready && !failed && (
        <div className="tasks__list" aria-hidden="true">
          <Skeleton height={104} />
          <Skeleton height={104} />
        </div>
      )}
      {failed && (
        <ErrorState
          error={failed instanceof ApiError ? failed : new ApiError('unexpected', 'Не удалось загрузить предложения.')}
          onRetry={() => {
            void offers.refetch();
            void pitches.refetch();
          }}
        />
      )}
      {ready && items.length === 0 && (
        <EmptyState
          title="Предложений пока нет"
          description={
            company
              ? 'Откройте профиль блогера и нажмите «Предложить сотрудничество».'
              : 'Откройте страницу компании из задания или заказа и нажмите «Предложить рекламу». Предложения компаний тоже появятся здесь.'
          }
          action={
            <Link className="btn btn--primary" to={company ? '/catalog' : '/tasks'}>
              <span className="btn__label">{company ? 'К каталогу' : 'К заданиям'}</span>
            </Link>
          }
        />
      )}
      {ready && <Group title="Открытые" items={items.filter((item) => item.open)} />}
      {!company && <Customers />}
      {ready && <Group title="Закрытые" items={items.filter((item) => !item.open)} />}
    </div>
  );
}

function Group({ title, items }: { title: string; items: Item[] }) {
  if (items.length === 0) return null;
  return (
    <section className="tasks__group" aria-label={title}>
      <h2>{title}</h2>
      <ul className="tasks__list">
        {items.map((item) => (
          <Fragment key={item.id}>{item.row}</Fragment>
        ))}
      </ul>
    </section>
  );
}

const DEALS = { one: 'сделка с вами', few: 'сделки с вами', many: 'сделок с вами' };

/** Компании, с которыми блогер уже работал: им проще всего предложить ещё одну рекламу. */
function Customers() {
  const back = useBackState('Предложения');
  const orders = useQuery({ queryKey: orderKeys.list, queryFn: ordersApi.list, staleTime: 30_000 });
  const [pitching, setPitching] = useState<{ id: string; name: string } | null>(null);
  const customers = new Map<string, { name: string; deals: number }>();
  for (const order of orders.data ?? []) {
    if (order.viewerSide !== 'blogger' || order.status !== 'completed' || order.customerIsBlogger) continue;
    const known = customers.get(order.companyProfileId);
    customers.set(order.companyProfileId, { name: known?.name ?? order.companyName, deals: (known?.deals ?? 0) + 1 });
  }
  if (customers.size === 0) return null;

  return (
    <section className="tasks__group" aria-label="Ваши заказчики">
      <h2>Ваши заказчики</h2>
      <ul className="tasks__list">
        {[...customers].map(([id, customer]) => (
          <li key={id} className="customer-row">
            <span className="customer-row__who">
              <Link to={`/companies/${id}`} state={back}>
                {customer.name}
              </Link>
              <span>{plural(customer.deals, DEALS)}</span>
            </span>
            <Button variant="secondary" onClick={() => setPitching({ id, name: customer.name })} aria-label={`Предложить рекламу: ${customer.name}`}>
              Предложить рекламу
            </Button>
          </li>
        ))}
      </ul>
      {pitching && <PitchDialog companyProfileId={pitching.id} companyName={pitching.name} onClose={() => setPitching(null)} />}
    </section>
  );
}

function PitchRow({ pitch }: { pitch: Pitch }) {
  const back = useBackState('Предложения');
  const status = pitchStatus(pitch);
  return (
    <li>
      <Link className="task-row" to={`/pitches/${pitch.id}`} state={back}>
        <span className="task-row__main">
          <strong className="task-row__title">{pitch.title}</strong>
          <span className="task-row__where">{pitchWhere(pitch)}</span>
          <span className="task-row__company">{pitch.viewerSide === 'blogger' ? pitch.company.name : `@${pitch.handle}`}</span>
        </span>
        <span className="task-row__money">
          <strong>{formatMoney(pitch.price)}</strong>
          <span>{pitch.state === 'open' ? 'цена сейчас' : 'последняя цена'}</span>
        </span>
        <span className="task-row__foot">
          <span className={`order-status order-status--${status.tone}`}>{status.label}</span>
          <span>{pitch.state === 'open' ? `Ответ до ${offerDay(pitch.respondBy)}` : `Отправлено ${offerDay(pitch.createdAt)}`}</span>
        </span>
      </Link>
    </li>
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
