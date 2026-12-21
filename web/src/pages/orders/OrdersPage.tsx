import { useQuery } from '@tanstack/react-query';
import { MessageCircle } from 'lucide-react';
import { useId, useRef, type KeyboardEvent } from 'react';
import { Link, useSearchParams } from 'react-router';
import { needsAttention, nextStep, type NextStep } from '@/features/orders/orderNext';
import { sideOf } from '@/features/orders/orderText';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { AccountRole, Order } from '@/shared/api/types';
import { useSession } from '@/shared/auth';
import { formatWeekdayDayMonth } from '@/shared/lib/date';
import { plural } from '@/shared/lib/format';
import { useNow } from '@/shared/lib/useNow';
import { formatMoney } from '@/shared/money/formatMoney';
import { EmptyState, ErrorState, Skeleton, useBackState } from '@/shared/ui';
import './orders.css';

/** Сколько закрытых заказов отдаёт сервер (OrderService.ClosedShown); открытые — все. */
const CLOSED_SHOWN = 50;

type Show = 'action' | 'active' | 'closed' | 'all';

const TABS: { id: Show; label: string }[] = [
  { id: 'action', label: 'Нужно ваше действие' },
  { id: 'active', label: 'В работе' },
  { id: 'closed', label: 'Закрытые' },
  { id: 'all', label: 'Все' },
];
const SHOWS = TABS.map((t) => t.id);
const isShow = (value: string | null): value is Show => SHOWS.includes(value as Show);

interface Row {
  order: Order;
  side: AccountRole;
  step: NextStep;
}

/** Срочные — первыми, дальше по сроку: что раньше кончается, то выше. */
const bySoonest = (a: Row, b: Row) => Number(b.step.urgent) - Number(a.step.urgent) || a.step.sortAt - b.step.sortAt;
const byLatestClosed = (a: Row, b: Row) => b.step.sortAt - a.step.sortAt;

/**
 * Заказы вкладками: «Нужно ваше действие» (ваш ход или новые сообщения), «В работе» (ждём другую сторону
 * или день выхода), «Закрытые» и «Все». У каждой строки — что дальше и до когда; срочное (меньше суток) выделено.
 * Вкладка — в адресе (`?show=`); без неё открывается первая непустая.
 */
export function OrdersPage() {
  const session = useSession();
  const role = session.status === 'authenticated' ? session.user.role : 'company';
  const orders = useQuery({ queryKey: orderKeys.list, queryFn: ordersApi.list });
  const now = useNow();
  const [params, setParams] = useSearchParams();
  const buttons = useRef<(HTMLButtonElement | null)[]>([]);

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

  if (orders.data.length === 0) {
    return (
      <div className="page orders">
        <h1 className="page__title">Заказы</h1>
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
      </div>
    );
  }

  const rows: Row[] = orders.data.map((order) => {
    const side = sideOf(order, role);
    return { order, side, step: nextStep(order, side, now) };
  });
  const groups: Record<Exclude<Show, 'all'>, Row[]> = {
    action: rows.filter((r) => needsAttention(r.order, r.step)).sort(bySoonest),
    active: rows.filter((r) => r.step.turn !== 'closed' && !needsAttention(r.order, r.step)).sort(bySoonest),
    closed: rows.filter((r) => r.step.turn === 'closed').sort(byLatestClosed),
  };
  const count = (id: Show) => (id === 'all' ? rows.length : groups[id].length);

  const asked = params.get('show');
  const show: Show = isShow(asked) ? asked : groups.action.length > 0 ? 'action' : groups.active.length > 0 ? 'active' : 'all';

  const choose = (next: Show, focus = false) => {
    setParams(
      (current) => {
        const copy = new URLSearchParams(current);
        copy.set('show', next);
        return copy;
      },
      { replace: true, preventScrollReset: true },
    );
    if (focus) buttons.current[SHOWS.indexOf(next)]?.focus();
  };

  const onKey = (event: KeyboardEvent<HTMLDivElement>) => {
    const index = SHOWS.indexOf(show);
    const step = event.key === 'ArrowRight' ? 1 : event.key === 'ArrowLeft' ? -1 : 0;
    const target = event.key === 'Home' ? 0 : event.key === 'End' ? SHOWS.length - 1 : step === 0 ? null : (index + step + SHOWS.length) % SHOWS.length;
    const next = target === null ? undefined : SHOWS[target];
    if (!next) return;
    event.preventDefault();
    choose(next, true);
  };

  return (
    <div className="page orders">
      <h1 className="page__title">Заказы</h1>

      <div className="orders-tabs" role="tablist" aria-label="Какие заказы показать" onKeyDown={onKey}>
        {TABS.map((tab, index) => (
          <button
            key={tab.id}
            ref={(element) => {
              buttons.current[index] = element;
            }}
            type="button"
            role="tab"
            id={`orders-tab-${tab.id}`}
            aria-selected={show === tab.id}
            aria-controls="orders-panel"
            tabIndex={show === tab.id ? 0 : -1}
            className="orders-tabs__tab"
            onClick={() => choose(tab.id)}
          >
            {tab.label}
            <span className={`orders-tabs__count${tab.id === 'action' && count('action') > 0 ? ' orders-tabs__count--hot' : ''}`}>
              {count(tab.id)}
            </span>
          </button>
        ))}
      </div>

      <div className="orders__panel" role="tabpanel" id="orders-panel" aria-labelledby={`orders-tab-${show}`}>
        {show === 'all' ? (
          <>
            <OrderGroup title="Нужно ваше действие" rows={groups.action} />
            <OrderGroup title="В работе" rows={groups.active} />
            <OrderGroup title="Закрытые" rows={groups.closed} />
          </>
        ) : groups[show].length === 0 ? (
          <EmptyTab show={show} />
        ) : (
          <OrderList rows={groups[show]} />
        )}
        {(show === 'closed' || show === 'all') && groups.closed.length >= CLOSED_SHOWN && (
          <p className="orders__note">Показаны последние {CLOSED_SHOWN} закрытых заказов.</p>
        )}
      </div>
    </div>
  );
}

function EmptyTab({ show }: { show: Exclude<Show, 'all'> }) {
  if (show === 'action') {
    return (
      <EmptyState
        title="Сейчас ничего не ждёт вашего действия"
        description="Когда нужно будет ответить на заявку, оплатить, выложить или проверить пост, заказ появится здесь, а у «Заказы» в шапке загорится число."
      />
    );
  }
  return <EmptyState title={show === 'active' ? 'В работе заказов нет' : 'Закрытых заказов пока нет'} />;
}

function OrderGroup({ title, rows }: { title: string; rows: Row[] }) {
  const id = useId();
  if (rows.length === 0) return null;
  return (
    <section className="orders__group" aria-labelledby={id}>
      <h2 id={id}>
        {title} <span className="orders__count">{rows.length}</span>
      </h2>
      <OrderList rows={rows} />
    </section>
  );
}

function OrderList({ rows }: { rows: Row[] }) {
  const back = useBackState('Заказы');
  return (
    <ul className="orders__list">
      {rows.map(({ order, side, step }) => (
        <li key={order.id}>
          <Link
            className={`order-row order-row--${step.turn}${step.urgent ? ' order-row--urgent' : ''}`}
            to={`/orders/${order.id}`}
            state={back}
          >
            <span className="order-row__who">
              <strong>{side === 'blogger' ? order.companyName : `@${order.handle}`}</strong>
              <span>
                {formatLabel(order.platform, order.format)}, {PLATFORM_LABEL[order.platform]}
                {side === 'blogger' && <> @{order.handle}</>}
              </span>
            </span>
            <span className="order-row__date">{formatWeekdayDayMonth(order.publishOn)}</span>
            <span className="order-row__money">{formatMoney(order.price)}</span>
            <span className="order-row__next">
              <span className={`order-status order-status--${step.urgent ? 'urgent' : step.turn === 'closed' && order.status === 'completed' ? 'done' : step.turn}`}>
                {step.label}
              </span>
              {step.when && <span className="order-row__when">{step.when}</span>}
              <UnreadBadge count={toNumber(order.unreadMessages) ?? 0} />
            </span>
          </Link>
        </li>
      ))}
    </ul>
  );
}

const MESSAGES = { one: 'новое сообщение', few: 'новых сообщения', many: 'новых сообщений' };

/** Словами, а не одной цифрой: из-за новых сообщений заказ и попадает в «Нужно ваше действие». */
function UnreadBadge({ count }: { count: number }) {
  if (count === 0) return null;
  return (
    <span className="unread">
      <MessageCircle size={13} strokeWidth={2} aria-hidden="true" />
      {plural(count, MESSAGES)}
    </span>
  );
}
