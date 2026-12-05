import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router';
import { disputeKeys, disputesApi } from '@/features/orders/ordersApi';
import { formatLabel } from '@/features/profile/labels';
import { ApiError } from '@/shared/api/problem';
import { formatWeekdayDayMonth } from '@/shared/lib/date';
import { formatMoney } from '@/shared/money/formatMoney';
import { Card, EmptyState, ErrorState, Skeleton } from '@/shared/ui';
import './moderation.css';

/** Открытые споры, старые сверху: деньги заморожены, обе стороны ждут решения. */
export function DisputesQueue() {
  const queue = useQuery({ queryKey: disputeKeys.all, queryFn: disputesApi.list });

  return (
    <Card className="moderation" role="region" aria-labelledby="disputes-title">
      <div>
        <h2 id="disputes-title">Споры по заказам</h2>
        <p className="moderation__text">
          Компания не согласна с постом, оплата заморожена. Откройте спор, посмотрите пост и переписку, решите: оплатить блогеру или
          вернуть деньги компании.
        </p>
      </div>

      {queue.isPending && <Skeleton height={80} />}
      {queue.isError && (
        <ErrorState
          error={queue.error instanceof ApiError ? queue.error : new ApiError('unexpected', 'Не удалось загрузить споры.')}
          onRetry={() => void queue.refetch()}
        />
      )}
      {queue.data?.length === 0 && <EmptyState title="Споров нет" description="Новый спор появится здесь сразу, как компания его откроет." />}
      {queue.data && queue.data.length > 0 && (
        <ul className="moderation__list">
          {queue.data.map((order) => (
            <li key={order.id} className="dispute-item">
              <div className="dispute-item__who">
                <strong>
                  {order.companyName} — {order.bloggerName}
                </strong>
                <span className="moderation__text">
                  {formatLabel(order.platform, order.format)}, {formatWeekdayDayMonth(order.publishOn)}, {formatMoney(order.price)}
                </span>
                {order.disputeReason && <span className="dispute-item__reason">{order.disputeReason}</span>}
              </div>
              <Link className="btn btn--primary" to={`/admin/disputes/${order.id}`}>
                <span className="btn__label">Разобрать</span>
              </Link>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}
