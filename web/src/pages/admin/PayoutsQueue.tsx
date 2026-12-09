import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Copy } from 'lucide-react';
import { useState } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { paymentsApi, walletKeys } from '@/features/payments/paymentsApi';
import { ApiError } from '@/shared/api/problem';
import type { StaffPayout } from '@/shared/api/types';
import { formatMoney } from '@/shared/money/formatMoney';
import { Button, Card, EmptyState, ErrorState, FormAlert, Modal, Skeleton, TextArea, TextField, useToast } from '@/shared/ui';
import './moderation.css';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';

const requested = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });

type Action = { kind: 'paid' | 'reject'; payout: StaffPayout } | null;

/**
 * Выплаты блогерам: сотрудник переводит деньги в банке по реквизитам и отмечает перевод номером поручения.
 * Сверка проводок сверху — если она красная, выплаты лучше не делать и разобраться.
 */
export function PayoutsQueue() {
  const queue = useQuery({ queryKey: walletKeys.staffPayouts('requested'), queryFn: () => paymentsApi.staffPayouts('requested') });
  const ledger = useQuery({ queryKey: walletKeys.ledger, queryFn: paymentsApi.ledgerCheck });
  const [action, setAction] = useState<Action>(null);

  return (
    <Card className="moderation" aria-labelledby="payouts-title">
      <div>
        <h2 id="payouts-title">Выплаты блогерам</h2>
        <p className="moderation__text">
          Переведите сумму в банке по реквизитам и отметьте перевод номером платёжного поручения. Реквизиты неверные — отклоните с
          причиной, деньги вернутся блогеру на баланс.
        </p>
      </div>

      {ledger.data && (
        <p className={ledger.data.balanced ? 'ledger ledger--ok' : 'ledger ledger--bad'} role="status">
          {ledger.data.balanced
            ? 'Сверка денег: всё сходится.'
            : `Сверка денег не сходится (счетов с расхождением: ${ledger.data.mismatchedAccounts}). Не делайте выплаты, пока не разберётесь.`}
        </p>
      )}

      {queue.isPending && <Skeleton height={100} />}
      {queue.isError && (
        <ErrorState
          error={queue.error instanceof ApiError ? queue.error : new ApiError('unexpected', 'Не удалось загрузить выплаты.')}
          onRetry={() => void queue.refetch()}
        />
      )}
      {queue.data?.length === 0 && <EmptyState title="Выплат в очереди нет" description="Новые появятся, когда блогеры закажут вывод денег." />}
      {queue.data && queue.data.length > 0 && (
        <ul className="moderation__list">
          {queue.data.map((payout) => (
            <li key={payout.id} className="payout-item">
              <div className="payout-item__head">
                <strong className="payout-item__amount">{formatMoney(payout.amount)}</strong>
                <span className="moderation__text">
                  {payout.email}, заявка {requested.format(new Date(payout.createdAt))}
                </span>
              </div>
              <dl className="payout-item__requisites">
                <Requisite label="Получатель" value={payout.requisites.recipient} />
                <Requisite label="Банк" value={payout.requisites.bankName} />
                <Requisite label="МФО" value={payout.requisites.mfo} />
                <Requisite label="Расчётный счёт" value={payout.requisites.accountNumber} />
              </dl>
              <div className="moderation__actions">
                <Button onClick={() => setAction({ kind: 'paid', payout })}>Перевод сделан</Button>
                <Button variant="secondary" onClick={() => setAction({ kind: 'reject', payout })}>
                  Отклонить
                </Button>
              </div>
            </li>
          ))}
        </ul>
      )}

      {action && <PayoutDialog action={action} onClose={() => setAction(null)} />}
    </Card>
  );
}

function Requisite({ label, value }: { label: string; value: string }) {
  const toast = useToast();
  const copy = async () => {
    try {
      await navigator.clipboard.writeText(value);
      toast.show(`${label}: скопировано.`, 'success');
    } catch {
      toast.show('Не удалось скопировать — выделите вручную.', 'error');
    }
  };

  return (
    <div>
      <dt>{label}</dt>
      <dd>
        <span>{value}</span>
        <button type="button" className="payout-item__copy" onClick={() => void copy()} aria-label={`Скопировать: ${label}`}>
          <Copy size={14} strokeWidth={1.75} aria-hidden="true" />
        </button>
      </dd>
    </div>
  );
}

function PayoutDialog({ action, onClose }: { action: NonNullable<Action>; onClose: () => void }) {
  const toast = useToast();
  const queryClient = useQueryClient();
  const [text, setText] = useState('');
  const [fieldError, setFieldError] = useState<string | null>(null);
  const paid = action.kind === 'paid';

  const run = useMutation({
    mutationFn: () => (paid ? paymentsApi.markPaid(action.payout.id, text.trim()) : paymentsApi.rejectPayout(action.payout.id, text.trim())),
    onSuccess: async () => {
      toast.show(paid ? 'Выплата отмечена, блогеру ушло письмо.' : 'Выплата отклонена, деньги вернулись блогеру.', 'success');
      await queryClient.invalidateQueries({ queryKey: ['admin'] });
      onClose();
    },
  });

  const submit = () => {
    if (text.trim().length < (paid ? 1 : 3)) {
      setFieldError(paid ? 'Номер платёжного поручения из банка.' : 'Напишите блогеру, что исправить.');
      return;
    }
    setFieldError(null);
    run.mutate();
  };

  return (
    <Modal
      open
      title={paid ? `Перевод ${formatMoney(action.payout.amount)} сделан?` : 'Отклонить выплату?'}
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Отмена
          </Button>
          <Button variant={paid ? 'primary' : 'danger'} loading={run.isPending} loadingLabel="Сохраняем" onClick={submit}>
            {paid ? 'Отметить перевод' : 'Отклонить'}
          </Button>
        </>
      }
    >
      {run.isError && <FormAlert>{describeError(run.error)}</FormAlert>}
      {paid ? (
        <TextField label="Номер платёжного поручения" value={text} error={fieldError ?? undefined} onChange={(e) => setText(e.target.value)} />
      ) : (
        <TextArea
          label="Причина для блогера"
          rows={3}
          maxLength={300}
          value={text}
          error={fieldError ?? undefined}
          onChange={(e) => setText(e.target.value)}
        />
      )}
    </Modal>
  );
}
