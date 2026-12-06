import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { CircleCheck, FlaskConical } from 'lucide-react';
import { Link, useParams } from 'react-router';
import { describeError } from '@/features/auth/serverErrors';
import { paymentsApi, walletKeys } from '@/features/payments/paymentsApi';
import { ApiError } from '@/shared/api/problem';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, Card, EmptyState, ErrorState, FormAlert, Skeleton } from '@/shared/ui';
import './wallet.css';

/**
 * Страница оплаты пополнения. Пока подключён только тестовый провайдер: кнопка зачисляет деньги без оплаты.
 * С настоящим провайдером (Payme, Click) человек уйдёт на его страницу, а сюда вернётся смотреть статус.
 */
export function TopUpPage() {
  const { topUpId = '' } = useParams();
  const queryClient = useQueryClient();
  const topUp = useQuery({ queryKey: walletKeys.topUp(topUpId), queryFn: () => paymentsApi.topUp(topUpId) });

  const pay = useMutation({
    mutationFn: () => paymentsApi.completeSandbox(topUpId),
    onSuccess: async (updated) => {
      queryClient.setQueryData(walletKeys.topUp(topUpId), updated);
      await queryClient.invalidateQueries({ queryKey: walletKeys.all });
    },
  });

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

  return (
    <div className="page page--narrow top-up">
      <h1 className="page__title">Пополнение баланса</h1>
      <Card className="wallet__section">
        <p className="top-up__amount">{formatMoney(data.amount)}</p>

        {data.status === 'succeeded' ? (
          <div className="top-up__done" role="status">
            <CircleCheck size={22} strokeWidth={1.75} aria-hidden="true" />
            <span>Деньги на балансе. Можно заказывать размещение.</span>
          </div>
        ) : data.status === 'failed' ? (
          <FormAlert>Оплата не прошла. Создайте новое пополнение.</FormAlert>
        ) : data.status === 'refunded' ? (
          <FormAlert>Оплату вернули через платёжную систему — сумма списана с баланса.</FormAlert>
        ) : (
          <>
            <div className="top-up__sandbox">
              <FlaskConical size={18} strokeWidth={1.75} aria-hidden="true" />
              <p>
                Тестовый режим: настоящая оплата ещё не подключена. Кнопка зачислит сумму без списания денег — только для
                проверки сценария.
              </p>
            </div>
            {pay.isError && <FormAlert>{describeError(pay.error)}</FormAlert>}
            <Button loading={pay.isPending} loadingLabel="Оплачиваем" onClick={() => pay.mutate()}>
              Оплатить {formatMoney(data.amount)}
            </Button>
          </>
        )}

        <div className="top-up__links">
          <Link to="/wallet">К балансу</Link>
          {data.status === 'succeeded' && <Link to="/catalog">Выбрать блогера</Link>}
        </div>
      </Card>
    </div>
  );
}
