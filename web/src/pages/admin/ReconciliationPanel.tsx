import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { describeError } from '@/features/auth/serverErrors';
import { paymentsApi, walletKeys } from '@/features/payments/paymentsApi';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { ReconciliationReport } from '@/shared/api/types';
import { Button, Card, ErrorState, FormAlert, Skeleton } from '@/shared/ui';
import './moderation.css';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';

const ranAt = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });

/**
 * Сверка платежей Payme и Click с пополнениями, проводками и чеками. Сервер сам запускает её раз в сутки;
 * администратор может запустить сейчас. Расхождения сверка не исправляет — их разбирают руками.
 */
export function ReconciliationPanel({ canRun }: { canRun: boolean }) {
  const queryClient = useQueryClient();
  const reports = useQuery({ queryKey: walletKeys.reconciliation, queryFn: paymentsApi.reconciliationReports });
  const run = useMutation({
    mutationFn: paymentsApi.runReconciliation,
    // Итог новой сверки объявляет строка статуса ниже — отдельный тост не нужен.
    onSuccess: () => queryClient.invalidateQueries({ queryKey: walletKeys.reconciliation }),
  });

  const latest = reports.data?.[0];
  const earlier = reports.data?.slice(1, 8) ?? [];

  return (
    <Card className="moderation" aria-labelledby="reconciliation-title">
      <div className="moderation__head">
        <div>
          <h2 id="reconciliation-title">Сверка платежей</h2>
          <p className="moderation__text">
            Оплаты Payme и Click против пополнений, проводок и чеков за последние три дня. Запускается каждую ночь.
          </p>
        </div>
        {canRun && (
          <Button variant="secondary" loading={run.isPending} loadingLabel="Сверяем" onClick={() => run.mutate()}>
            Сверить сейчас
          </Button>
        )}
      </div>
      {run.isError && <FormAlert>{describeError(run.error)}</FormAlert>}

      {reports.isPending && <Skeleton height={80} />}
      {reports.isError && (
        <ErrorState
          error={reports.error instanceof ApiError ? reports.error : new ApiError('unexpected', 'Не удалось загрузить сверку.')}
          onRetry={() => void reports.refetch()}
        />
      )}
      {reports.data?.length === 0 && <p className="moderation__text">Сверка ещё не запускалась.</p>}
      {latest && <Latest report={latest} />}
      {earlier.length > 0 && (
        <details className="reconciliation__history">
          <summary>Предыдущие сверки</summary>
          <ul>
            {earlier.map((report) => (
              <li key={report.id}>
                {ranAt.format(new Date(report.ranAt))} — {describeOutcome(report)}
              </li>
            ))}
          </ul>
        </details>
      )}
    </Card>
  );
}

function describeOutcome(report: ReconciliationReport): string {
  const issues = toNumber(report.issueCount) ?? 0;
  return issues === 0 ? 'всё сходится' : `расхождений: ${issues}`;
}

function Latest({ report }: { report: ReconciliationReport }) {
  const issues = toNumber(report.issueCount) ?? 0;
  const checked = toNumber(report.checkedPayments) ?? 0;
  const cleaned = toNumber(report.cleanedUp) ?? 0;
  const who = report.trigger === 'staff' ? 'вручную' : 'по расписанию';

  return (
    <div className="reconciliation">
      <p className={issues === 0 ? 'ledger ledger--ok' : 'ledger ledger--bad'} role="status">
        {issues === 0
          ? `Последняя сверка ${ranAt.format(new Date(report.ranAt))} (${who}): всё сходится.`
          : `Последняя сверка ${ranAt.format(new Date(report.ranAt))} (${who}): расхождений ${issues}. Не делайте выплаты, пока не разберётесь.`}
      </p>
      <p className="moderation__text">
        Проверено оплат: {checked}. Закрыто по сроку: {cleaned}.
      </p>
      {report.issues.length > 0 && (
        <ul className="reconciliation__issues">
          {report.issues.map((issue) => (
            <li key={issue}>{issue}</li>
          ))}
        </ul>
      )}
    </div>
  );
}
