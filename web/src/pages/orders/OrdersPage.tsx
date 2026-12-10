import { useQuery } from '@tanstack/react-query';
import { MessageCircle } from 'lucide-react';
import { useId } from 'react';
import { Link } from 'react-router';
import { needsMyAction, isOpen, sideOf, STATUS_LABEL, STATUS_TONE } from '@/features/orders/orderText';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { AccountRole, Order } from '@/shared/api/types';
import { useSession } from '@/shared/auth';
import { formatWeekdayDayMonth } from '@/shared/lib/date';
import { plural, pluralWord } from '@/shared/lib/format';
import { formatMoney } from '@/shared/money/formatMoney';
import { EmptyState, ErrorState, Skeleton, useBackState } from '@/shared/ui';
import './orders.css';

/** Заказы: сначала те, где ход за мной, потом остальные открытые, потом закрытые. */
export function OrdersPage() {
  const session = useSession();
  const role = session.status === 'authenticated' ? session.user.role : 'company';
  const orders = useQuery({ queryKey: orderKeys.list, queryFn: ordersApi.list });

  if (orders.isPending) {
    return (
      <div className="page orders">
        <h1 className="page__title">Заказы</h1>
        <Skeleton height={88} />
        <Skeleton height={88} />
      </div>
    );
  }

  if (orders.isError) {
    return (
      <div className="page orders">
        <h1 className="page__title">Заказы</h1>
        <ErrorState
          error={orders.error instanceof ApiError ? orders.error : new ApiError('unexpected', 'Не удалось загрузить заказы.')}
          onRetry={() => void orders.refetch()}
        />
      </div>
    );
  }

  const mine = orders.data.filter((o) => needsMyAction(o, sideOf(o, role)));
  const waiting = orders.data.filter((o) => isOpen(o.status) && !needsMyAction(o, sideOf(o, role)));
  const closed = orders.data.filter((o) => !isOpen(o.status));

  return (
    <div className="page orders">
      <h1 className="page__title">Заказы</h1>

      {orders.data.length === 0 ? (
        <EmptyState
          title="Заказов пока нет"
          description={
            role === 'company'
              ? 'Выберите блогера в каталоге и закажите размещение на свободный день.'
              : 'Заказчики увидят вас в каталоге, когда у площадки будет цена и свободные даты.'
          }
          action={
            <Link className="btn btn--primary" to={role === 'company' ? '/catalog' : '/blogger'}>
              <span className="btn__label">{role === 'company' ? 'К каталогу' : 'В кабинет'}</span>
            </Link>
          }
        />
      ) : (
        <>
          <OrderGroup title="Ждут вашего действия" orders={mine} role={role} />
          <OrderGroup title="В работе" orders={waiting} role={role} />
          <OrderGroup title="Закрытые" orders={closed} role={role} />
        </>
      )}
    </div>
  );
}

function OrderGroup({ title, orders, role }: { title: string; orders: Order[]; role: AccountRole }) {
  const back = useBackState('Заказы');
  const id = useId();
  if (orders.length === 0) return null;
  return (
    <section className="orders__group" aria-labelledby={id}>
      <h2 id={id}>
        {title} <span className="orders__count">{orders.length}</span>
      </h2>
      <ul className="orders__list">
        {orders.map((order) => (
          <li key={order.id}>
            <Link className="order-row" to={`/orders/${order.id}`} state={back}>
              <span className="order-row__who">
                <strong>{sideOf(order, role) === 'blogger' ? order.companyName : `@${order.handle}`}</strong>
                <span>
                  {formatLabel(order.platform, order.format)}, {PLATFORM_LABEL[order.platform]}
                  {sideOf(order, role) === 'blogger' && <> @{order.handle}</>}
                </span>
              </span>
              <span className="order-row__date">{formatWeekdayDayMonth(order.publishOn)}</span>
              <span className="order-row__money">{formatMoney(order.price)}</span>
              <span className="order-row__status">
                <span className={`order-status order-status--${STATUS_TONE[order.status]}`}>{STATUS_LABEL[order.status]}</span>
                <UnreadBadge count={toNumber(order.unreadMessages) ?? 0} />
              </span>
            </Link>
          </li>
        ))}
      </ul>
    </section>
  );
}

const MESSAGES = { one: 'новое сообщение', few: 'новых сообщения', many: 'новых сообщений' };

function UnreadBadge({ count }: { count: number }) {
  if (count === 0) return null;
  return (
    <span className="unread" title={plural(count, MESSAGES)}>
      <MessageCircle size={13} strokeWidth={2} aria-hidden="true" />
      {count}
      <span className="visually-hidden"> {pluralWord(count, MESSAGES)}</span>
    </span>
  );
}
