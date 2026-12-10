import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { CircleCheck, ExternalLink, FlaskConical } from 'lucide-react';
import { useEffect } from 'react';
import { Link, useParams } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { METHOD_TITLE, methodOf } from '@/features/payments/methods';
import { paymentsApi, walletKeys } from '@/features/payments/paymentsApi';
import { ReceiptLink } from '@/features/payments/ReceiptLink';
import { ApiError } from '@/shared/api/problem';
import type { TopUp } from '@/shared/api/types';
import { formatMoney } from '@/shared/money/formatMoney';
import { BackLink, Button, Card, EmptyState, ErrorState, FormAlert, Skeleton, Spinner } from '@/shared/ui';
import './wallet.css';

/** Пока ждём подтверждения от Payme или Click, спрашиваем сервер раз в несколько секунд. */
const POLL_MS = 4000;

/**
 * Страница пополнения: отсюда уходят платить в Payme или Click и сюда же возвращаются — страница показывает,
 * зачислены ли деньги и где чек. Тестовая оплата (только при разработке) зачисляет сумму кнопкой.
 */
export function TopUpPage() {
  const { topUpId = '' } = useParams();
  const queryClient = useQueryClient();
  const topUp = useQuery({
    queryKey: walletKeys.topUp(topUpId),
    queryFn: () => paymentsApi.topUp(topUpId),
    refetchInterval: (query) =>
      query.state.data?.status === 'pending' && methodOf(query.state.data) !== 'sandbox' ? POLL_MS : false,
  });

  // Платёжная система подтвердила или отменила оплату — баланс, история и чеки на других экранах устарели.
  const status = topUp.data?.status;
  useEffect(() => {
    if (status && status !== 'pending') {
      void queryClient.invalidateQueries({ queryKey: walletKeys.all, predicate: (q) => q.queryKey[1] !== 'top-up' });
    }
  }, [status, queryClient]);

  if (topUp.isPending) {
    return (
      <div className="page page--narrow">
        <Skeleton height={200} />
      </div>
    );
  }

  if (topUp.isError) {
    return (
      <div className="page page--narrow">
        <BackLink to="/wallet" label="Баланс" />
        {topUp.error instanceof ApiError && topUp.error.status === 404 ? (
          <EmptyState title="Пополнение не найдено" description="Ссылка устарела или пополнение создано в другом аккаунте." />
        ) : (
          <ErrorState
            error={topUp.error instanceof ApiError ? topUp.error : new ApiError('unexpected', 'Не удалось загрузить пополнение.')}
            onRetry={() => void topUp.refetch()}
          />
        )}
      </div>
    );
  }

  const data = topUp.data;
  const method = methodOf(data);

  return (
    <div className="page page--narrow top-up">
      <BackLink to="/wallet" label="Баланс" />
      <h1 className="page__title">Пополнение баланса</h1>
      <Card className="wallet__section">
        <p className="top-up__amount">{formatMoney(data.amount)}</p>

        {data.status === 'succeeded' ? (
          <>
            <div className="top-up__done" role="status">
              <CircleCheck size={22} strokeWidth={1.75} aria-hidden="true" />
              <span>Деньги на балансе. Можно заказывать размещение.</span>
            </div>
            {method !== 'sandbox' && <Receipt topUp={data} />}
          </>
        ) : data.status === 'failed' ? (
          <FormAlert>Оплата не прошла или время на неё вышло. Создайте новое пополнение — деньги с карты не списаны.</FormAlert>
        ) : data.status === 'refunded' ? (
          <>
            <FormAlert>Оплату вернули через {METHOD_TITLE[method]} — сумма списана с баланса и вернётся на карту.</FormAlert>
            {data.refundReceiptUrl && (
              <p className="wallet__text">
                <ReceiptLink href={data.refundReceiptUrl}>Чек возврата</ReceiptLink>
              </p>
            )}
          </>
        ) : method === 'sandbox' ? (
          <SandboxPay topUp={data} />
        ) : (
          <ProviderPay topUp={data} checking={topUp.isFetching} onCheck={() => void topUp.refetch()} />
        )}

        <div className="top-up__links">
          <Link to="/wallet">К балансу</Link>
          {data.status === 'succeeded' && <Link to="/catalog">Выбрать блогера</Link>}
        </div>
      </Card>
    </div>
  );
}

/** Ждём оплату у платёжной системы: ссылка туда и понятное «что будет дальше». */
function ProviderPay({ topUp, checking, onCheck }: { topUp: TopUp; checking: boolean; onCheck: () => void }) {
  const title = METHOD_TITLE[methodOf(topUp)];
  return (
    <div className="top-up__provider">
      <ol className="top-up__steps">
        <li>Откроется страница {title} — оплатите картой или в приложении.</li>
        <li>После оплаты вернитесь сюда: деньги появятся на балансе в течение минуты.</li>
        <li>Электронный чек придёт от {title} и появится здесь и в истории пополнений.</li>
      </ol>
      <a className="btn btn--primary" href={topUp.paymentUrl}>
        <span className="btn__label">Оплатить в {title}</span>
        <ExternalLink size={16} strokeWidth={1.75} aria-hidden="true" />
      </a>
      <div className="top-up__wait">
        {checking ? <Spinner size={16} label="Проверяем оплату" /> : null}
        <span role="status">Ждём подтверждение от {title}.</span>
        <Button variant="ghost" onClick={onCheck} disabled={checking}>
          Проверить оплату
        </Button>
      </div>
    </div>
  );
}

function SandboxPay({ topUp }: { topUp: TopUp }) {
  const queryClient = useQueryClient();
  const pay = useMutation({
    mutationFn: () => paymentsApi.completeSandbox(topUp.id),
    onSuccess: async (updated) => {
      queryClient.setQueryData(walletKeys.topUp(topUp.id), updated);
      await queryClient.invalidateQueries({ queryKey: walletKeys.all });
    },
  });

  return (
    <>
      <div className="top-up__sandbox">
        <FlaskConical size={18} strokeWidth={1.75} aria-hidden="true" />
        <p>Тестовый режим: кнопка зачислит сумму без списания денег — только для проверки сценария.</p>
      </div>
      {pay.isError && <FormAlert>{describeError(pay.error)}</FormAlert>}
      <Button loading={pay.isPending} loadingLabel="Оплачиваем" onClick={() => pay.mutate()}>
        Оплатить {formatMoney(topUp.amount)}
      </Button>
    </>
  );
}

function Receipt({ topUp }: { topUp: TopUp }) {
  return topUp.receiptUrl ? (
    <p className="wallet__text">
      <ReceiptLink href={topUp.receiptUrl}>Электронный чек</ReceiptLink> — на сайте налоговой, его можно показать бухгалтеру.
    </p>
  ) : (
    <p className="wallet__text">Электронный чек появится здесь и в истории пополнений, обычно в течение часа.</p>
  );
}
