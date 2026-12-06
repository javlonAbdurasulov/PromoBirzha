import { keepPreviousData, useMutation, useQuery } from '@tanstack/react-query';
import { useState, type FormEvent } from 'react';
import { useNavigate } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { groupDigits, minorToSums, sumsToMinor } from '@/features/profile/money';
import { paymentsApi, walletKeys } from '@/features/payments/paymentsApi';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { Operation, OperationKind, Wallet } from '@/shared/api/types';
import { useSession } from '@/shared/auth';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, Card, ErrorState, FormAlert, Skeleton, TextField } from '@/shared/ui';
import { PayoutSection } from './PayoutSection';
import './wallet.css';

const KIND_LABEL: Record<OperationKind, string> = {
  topUp: 'Пополнение',
  orderPayment: 'Оплата заказа',
  orderRefund: 'Возврат за заказ',
  orderIncome: 'Оплата за пост',
  payout: 'Выплата на счёт',
  payoutReturned: 'Выплата вернулась',
  topUpRefund: 'Возврат оплаты пополнения',
};

const moment = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });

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
          {role === 'company' && <TopUpForm wallet={wallet.data} />}
          {role === 'blogger' && <PayoutSection wallet={wallet.data} />}
        </>
      )}

      <Operations />
    </div>
  );
}

function Summary({ wallet, role }: { wallet: Wallet; role: string | null }) {
  const inOrdersHint =
    role === 'company'
      ? 'Заморожено в открытых заказах. Вернётся, если блогер откажется или не ответит.'
      : 'Придёт после выхода постов по принятым заказам, уже за вычетом комиссии.';

  return (
    <section className="wallet__summary" aria-label="Баланс">
      <div className="wallet__main">
        <span className="wallet__label">Доступно</span>
        <strong className="wallet__amount">{formatMoney(wallet.available)}</strong>
      </div>
      <dl className="wallet__facts">
        <div>
          <dt>{role === 'company' ? 'В заказах' : 'Ожидается'}</dt>
          <dd>{formatMoney(wallet.inOrders)}</dd>
          <p>{inOrdersHint}</p>
        </div>
        {role === 'blogger' && (
          <div>
            <dt>Выплаты в работе</dt>
            <dd>{formatMoney(wallet.payoutsInProgress)}</dd>
            <p>Списаны с баланса и ждут перевода в банк.</p>
          </div>
        )}
        {role === 'blogger' && (
          <div>
            <dt>Комиссия платформы</dt>
            <dd>{String(toNumber(wallet.commissionPercent) ?? 0).replace('.', ',')} %</dd>
            <p>Удерживается из оплаты за пост. Заказчик платит цену из вашего прайса.</p>
          </div>
        )}
      </dl>
    </section>
  );
}

function TopUpForm({ wallet }: { wallet: Wallet }) {
  const navigate = useNavigate();
  const [sums, setSums] = useState('');
  const [error, setError] = useState<string | null>(null);
  const min = minorToSums(wallet.minTopUp.amount);

  const create = useMutation({
    mutationFn: () => paymentsApi.createTopUp(sums),
    onSuccess: (topUp) => void navigate(`/wallet/top-ups/${topUp.id}`),
    onError: (e) => setError(e instanceof ApiError ? (e.fieldErrors['amount']?.[0] ?? describeError(e)) : describeError(e)),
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
      <p className="wallet__text">Деньги нужны, чтобы заказать размещение: цена поста замораживается до его выхода.</p>
      <form className="wallet__inline" onSubmit={submit} noValidate>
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
      </form>
    </Card>
  );
}

function Operations() {
  const [page, setPage] = useState(1);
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
            <OperationRow key={operation.id} operation={operation} />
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

function OperationRow({ operation }: { operation: Operation }) {
  const incoming = !operation.amount.amount.startsWith('-');
  return (
    <li className="operation">
      <div>
        <span className="operation__kind">{KIND_LABEL[operation.kind]}</span>
        <span className="operation__when">{moment.format(new Date(operation.createdAt))}</span>
      </div>
      <div className="operation__money">
        <strong className={incoming ? 'operation__in' : 'operation__out'}>
          {incoming ? '+' : '−'}
          {formatMoney({ ...operation.amount, amount: operation.amount.amount.replace('-', '') })}
        </strong>
        <span className="operation__when">остаток {formatMoney(operation.balanceAfter)}</span>
      </div>
    </li>
  );
}
