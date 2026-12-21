import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { Link, useNavigate } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { isMoneyHeld, onlinePart, sideOf, STATUS_LABEL } from '@/features/orders/orderText';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { formatLabel } from '@/features/profile/labels';
import { groupDigits, minorToSums, sumsToMinor } from '@/features/profile/money';
import { availableMethods, METHOD_HINT, METHOD_TITLE, methodOf, TOP_UP_STATE } from '@/features/payments/methods';
import { paymentsApi, walletKeys } from '@/features/payments/paymentsApi';
import { ReceiptLink } from '@/features/payments/ReceiptLink';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { AccountRole, Operation, OperationKind, PaymentMethod, TopUp, Wallet } from '@/shared/api/types';
import { useSession } from '@/shared/auth';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, Card, ErrorState, FormAlert, Skeleton, TextField, useBackState } from '@/shared/ui';
import { PayoutSection } from './PayoutSection';
import './wallet.css';
import { formatWeekdayDayMonth, PLATFORM_TIME_ZONE } from '@/shared/lib/date';

const KIND_LABEL: Record<OperationKind, string> = {
  topUp: 'Пополнение',
  orderPayment: 'Оплата заказа',
  orderRefund: 'Возврат за заказ',
  orderIncome: 'Оплата за пост',
  payout: 'Выплата на счёт',
  payoutReturned: 'Выплата вернулась',
  topUpRefund: 'Возврат оплаты пополнения',
  platformFee: 'Сбор платформы за размещение',
};

const moment = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });

/** Баланс: у компании — пополнение и заморозка под заказы, у блогера — заработок и вывод на счёт. */
export function WalletPage() {
  const session = useSession();
  const role = session.status === 'authenticated' ? session.user.role : null;
  const wallet = useQuery({ queryKey: walletKeys.wallet, queryFn: paymentsApi.wallet });

  return (
    <div className="page wallet">
      <h1 className="page__title">Баланс</h1>

      {wallet.isPending && <Skeleton height={140} />}
      {wallet.isError && (
        <ErrorState
          error={wallet.error instanceof ApiError ? wallet.error : new ApiError('unexpected', 'Не удалось загрузить баланс.')}
          onRetry={() => void wallet.refetch()}
        />
      )}
      {wallet.data && (
        <>
          <Summary wallet={wallet.data} role={role} />
          {(role === 'company' || role === 'blogger') && <TopUpForm wallet={wallet.data} />}
          {(role === 'company' || role === 'blogger') && <TopUps />}
          {role === 'blogger' && <PayoutSection wallet={wallet.data} />}
        </>
      )}

      <Operations />
    </div>
  );
}

function Summary({ wallet, role }: { wallet: Wallet; role: AccountRole | null }) {
  const [open, setOpen] = useState<'company' | 'blogger' | null>(null);
  // Блогер может быть и исполнителем, и заказчиком (ADR 0023): «ожидается» и «заморожено» показываем раздельно.
  const held = wallet.held ?? (role === 'company' ? wallet.inOrders : { ...wallet.inOrders, amount: '0' });
  const expected = wallet.expected ?? (role === 'blogger' ? wallet.inOrders : { ...wallet.inOrders, amount: '0' });
  const toggle = (side: 'company' | 'blogger') => setOpen(open === side ? null : side);

  return (
    <section className="wallet__summary" aria-label="Баланс">
      <div className="wallet__main">
        <span className="wallet__label">Доступно</span>
        <strong className="wallet__amount">{formatMoney(wallet.available)}</strong>
      </div>
      <dl className="wallet__facts">
        {role === 'blogger' && (
          <div>
            <dt>Ожидается</dt>
            <dd>{formatMoney(expected)}</dd>
            <p>Придёт после выхода постов по принятым заказам — оплата через сайт за вычетом сбора. Наличные сюда не входят.</p>
            {expected.amount !== '0' && (
              <button type="button" className="wallet__toggle" aria-expanded={open === 'blogger'} onClick={() => toggle('blogger')}>
                {open === 'blogger' ? 'Скрыть' : 'По каким заказам'}
              </button>
            )}
          </div>
        )}
        {(role === 'company' || held.amount !== '0') && (
          <div>
            <dt>{role === 'company' ? 'В заказах' : 'Заморожено в ваших заказах'}</dt>
            <dd>{formatMoney(held)}</dd>
            <p>Заморожено в заказах, которые блогеры приняли. Уйдёт блогеру после выхода поста или вернётся, если заказ сорвётся.</p>
            {held.amount !== '0' && (
              <button type="button" className="wallet__toggle" aria-expanded={open === 'company'} onClick={() => toggle('company')}>
                {open === 'company' ? 'Скрыть' : 'По каким заказам'}
              </button>
            )}
          </div>
        )}
        {role === 'blogger' && (
          <div>
            <dt>Выплаты в работе</dt>
            <dd>{formatMoney(wallet.payoutsInProgress)}</dd>
            <p>Списаны с баланса и ждут перевода в банк.</p>
          </div>
        )}
        {role === 'blogger' && (
          <div>
            <dt>Сбор платформы</dt>
            <dd>{formatMoney(wallet.platformFee)} за размещение</dd>
            <p>Списывается с баланса, когда приходит оплата за пост. Процента с цены нет.</p>
          </div>
        )}
      </dl>
      {open && role && <HeldOrders side={open} role={role} />}
    </section>
  );
}

/** Из чего складывается «В заказах» / «Ожидается»: кому и сколько заморожено, сколько придёт и когда. */
function HeldOrders({ side, role }: { side: 'company' | 'blogger'; role: AccountRole }) {
  const back = useBackState('Баланс');
  const orders = useQuery({ queryKey: orderKeys.list, queryFn: ordersApi.list });
  if (orders.isPending) return <Skeleton height={48} />;
  if (orders.isError) return <p className="wallet__held-empty">Не удалось загрузить заказы.</p>;

  const held = orders.data.filter(
    (order) =>
      sideOf(order, role) === side && isMoneyHeld(order) && (side === 'company' || order.status === 'accepted' || order.status === 'published'),
  );
  if (held.length === 0) return <p className="wallet__held-empty">Открытых оплаченных заказов нет.</p>;

  return (
    <ul className="wallet__held" aria-label={side === 'company' ? 'Заморожено в заказах' : 'Ожидается по заказам'}>
      {held.map((order) => (
        <li key={order.id}>
          <div className="wallet__held-order">
            <Link to={`/orders/${order.id}`} state={back} className="wallet__held-link">
              {side === 'company' ? `@${order.handle}` : order.companyName} · {formatLabel(order.platform, order.format)},{' '}
              {formatWeekdayDayMonth(order.publishOn)}
            </Link>
            <span className="wallet__held-meta">
              {order.topic ? `Реклама: ${order.topic} · ` : ''}
              {STATUS_LABEL[order.status]}
            </span>
          </div>
          <strong>{formatMoney(side === 'company' ? onlinePart(order) : order.bloggerPayout)}</strong>
        </li>
      ))}
    </ul>
  );
}

function TopUpForm({ wallet }: { wallet: Wallet }) {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const methods = availableMethods(wallet.methods);
  const [sums, setSums] = useState('');
  const [chosen, setChosen] = useState<PaymentMethod>(methods[0] ?? 'sandbox');
  const [error, setError] = useState<string | null>(null);
  const min = minorToSums(wallet.minTopUp.amount);
  const method = methods.includes(chosen) ? chosen : (methods[0] ?? 'sandbox');

  const create = useMutation({
    mutationFn: () => paymentsApi.createTopUp(sums, method),
    onSuccess: (topUp) => {
      void queryClient.invalidateQueries({ queryKey: walletKeys.topUps });
      void navigate(`/wallet/top-ups/${topUp.id}`);
    },
    onError: (e) =>
      setError(
        e instanceof ApiError ? (e.fieldErrors['amount']?.[0] ?? e.fieldErrors['method']?.[0] ?? describeError(e)) : describeError(e),
      ),
  });

  const submit = (event: FormEvent) => {
    event.preventDefault();
    const minor = sumsToMinor(sums);
    if (minor === null || BigInt(minor) < BigInt(wallet.minTopUp.amount)) {
      setError(`Не меньше ${groupDigits(min)} сум, целым числом.`);
      return;
    }
    setError(null);
    create.mutate();
  };

  return (
    <Card className="wallet__section" aria-labelledby="top-up-title">
      <h2 id="top-up-title">Пополнить баланс</h2>
      <p className="wallet__text">
        Деньги нужны, чтобы заказать размещение: цена поста замораживается до его выхода. На каждую оплату приходит
        электронный чек.
      </p>
      <form className="wallet__form" onSubmit={submit} noValidate>
        {methods.length > 1 && (
          <fieldset className="pay-methods">
            <legend>Способ оплаты</legend>
            {methods.map((m) => (
              <label key={m} className={m === method ? 'pay-method pay-method--on' : 'pay-method'}>
                <input type="radio" name="method" value={m} checked={m === method} onChange={() => setChosen(m)} />
                <span className="pay-method__title">{METHOD_TITLE[m]}</span>
                <span className="pay-method__hint">{METHOD_HINT[m]}</span>
              </label>
            ))}
          </fieldset>
        )}
        <div className="wallet__inline">
        <TextField
          label="Сумма, сум"
          inputMode="numeric"
          value={sums}
          error={error ?? undefined}
          hint={`От ${groupDigits(min)} сум`}
          onChange={(event) => setSums(groupDigits(event.target.value))}
        />
        <Button type="submit" loading={create.isPending} loadingLabel="Создаём">
          Перейти к оплате
        </Button>
        </div>
      </form>
    </Card>
  );
}

const day = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short', year: 'numeric', timeZone: PLATFORM_TIME_ZONE });
const SHOWN = 5;

/** Пополнения компании с чеками: чек — ссылка на сайт налоговой, его можно показать бухгалтеру. */
function TopUps() {
  const topUps = useQuery({ queryKey: walletKeys.topUps, queryFn: paymentsApi.topUps });
  const [all, setAll] = useState(false);

  if (!topUps.data || topUps.data.length === 0) return null;
  const list = all ? topUps.data : topUps.data.slice(0, SHOWN);

  return (
    <Card className="wallet__section" aria-labelledby="top-ups-title">
      <h2 id="top-ups-title">Пополнения и чеки</h2>
      <ul className="top-ups">
        {list.map((topUp) => (
          <TopUpRow key={topUp.id} topUp={topUp} />
        ))}
      </ul>
      {topUps.data.length > SHOWN && (
        <Button variant="secondary" onClick={() => setAll(!all)}>
          {all ? 'Свернуть' : `Показать все (${topUps.data.length})`}
        </Button>
      )}
    </Card>
  );
}

function TopUpRow({ topUp }: { topUp: TopUp }) {
  return (
    <li className={`top-up-row top-up-row--${topUp.status}`}>
      <div>
        <strong className="top-up-row__amount">{formatMoney(topUp.amount)}</strong>
        <span className="operation__when">
          {day.format(new Date(topUp.createdAt))}, {METHOD_TITLE[methodOf(topUp)]}
        </span>
      </div>
      <div className="top-up-row__side">
        <span className="top-up-row__state">{TOP_UP_STATE[topUp.status]}</span>
        <TopUpLinks topUp={topUp} />
      </div>
    </li>
  );
}

function TopUpLinks({ topUp }: { topUp: TopUp }) {
  if (topUp.status === 'pending') return <Link to={`/wallet/top-ups/${topUp.id}`}>Оплатить</Link>;
  if (methodOf(topUp) === 'sandbox' || topUp.status === 'failed') return null;
  return (
    <span className="top-up-row__links">
      {topUp.receiptUrl ? <ReceiptLink href={topUp.receiptUrl}>Чек</ReceiptLink> : <span>Чек готовится</span>}
      {topUp.refundReceiptUrl && <ReceiptLink href={topUp.refundReceiptUrl}>Чек возврата</ReceiptLink>}
    </span>
  );
}

function Operations() {
  const [page, setPage] = useState(1);
  // Чеки — в списке пополнений; тот же запрос, что у раздела «Пополнения и чеки», второй раз не уходит.
  const topUps = useQuery({ queryKey: walletKeys.topUps, queryFn: paymentsApi.topUps });
  const topUpById = new Map((topUps.data ?? []).map((topUp) => [topUp.id, topUp]));
  const operations = useQuery({
    queryKey: walletKeys.operations(page),
    queryFn: () => paymentsApi.operations(page),
    placeholderData: keepPreviousData,
  });

  const total = toNumber(operations.data?.total) ?? 0;
  const size = toNumber(operations.data?.pageSize) ?? 20;
  const pages = Math.ceil(total / size);

  return (
    <Card className="wallet__section" aria-labelledby="operations-title">
      <h2 id="operations-title">История</h2>
      {operations.isPending && <Skeleton height={120} />}
      {operations.isError && <FormAlert>Не удалось загрузить историю.</FormAlert>}
      {operations.data && operations.data.items.length === 0 && <p className="wallet__text">Движений по балансу пока не было.</p>}
      {operations.data && operations.data.items.length > 0 && (
        <ul className="operations">
          {operations.data.items.map((operation) => (
            <OperationRow
              key={operation.id}
              operation={operation}
              topUp={operation.topUpId ? topUpById.get(operation.topUpId) : undefined}
            />
          ))}
        </ul>
      )}
      {pages > 1 && (
        <nav className="wallet__pager" aria-label="Страницы истории">
          <Button variant="secondary" disabled={page <= 1} onClick={() => setPage(page - 1)}>
            Новее
          </Button>
          <span>
            {page} из {pages}
          </span>
          <Button variant="secondary" disabled={page >= pages} onClick={() => setPage(page + 1)}>
            Старше
          </Button>
        </nav>
      )}
    </Card>
  );
}

function OperationRow({ operation, topUp }: { operation: Operation; topUp: TopUp | undefined }) {
  const back = useBackState('Баланс');
  const incoming = !operation.amount.amount.startsWith('-');
  const receipt = operation.kind === 'topUpRefund' ? topUp?.refundReceiptUrl : topUp?.receiptUrl;
  return (
    <li className="operation">
      <div>
        <span className="operation__kind">
          {KIND_LABEL[operation.kind]}
          {operation.orderId && (
            <>
              {' · '}
              <Link to={`/orders/${operation.orderId}`} state={back}>заказ</Link>
            </>
          )}
        </span>
        <span className="operation__when">{moment.format(new Date(operation.createdAt))}</span>
        {receipt && (
          <span className="operation__receipt">
            <ReceiptLink href={receipt}>{operation.kind === 'topUpRefund' ? 'Чек возврата' : 'Чек'}</ReceiptLink>
          </span>
        )}
      </div>
      <div className="operation__money">
        <strong className={incoming ? 'operation__in' : 'operation__out'}>
          {incoming ? '+' : '−'}
          {formatMoney({ ...operation.amount, amount: operation.amount.amount.replace('-', '') })}
        </strong>
      </div>
    </li>
  );
}
