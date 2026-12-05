import { BellRing, Settings } from 'lucide-react';
import { Link } from 'react-router';
import { NotificationItem } from '@/entities/notification/NotificationItem';
import { useMarkRead, useNotifications } from '@/features/notifications/useNotifications';
import { ApiError } from '@/shared/api/problem';
import { plural } from '@/shared/lib/format';
import { Button, Card, EmptyState, ErrorState, Skeleton } from '@/shared/ui';
import './notifications.css';

/** Все уведомления: новые сверху, по 30, дальше — «Показать раньше». */
export function NotificationsPage() {
  const { query, items, unread } = useNotifications();
  const markRead = useMarkRead();

  return (
    <div className="page notifications">
      <div className="notifications__head">
        <div>
          <h1 className="page__title">Уведомления</h1>
          <p className="page__lead">
            {unread > 0 ? `Непрочитанных: ${unread}.` : 'Всё прочитано.'} Куда ещё их присылать — почтой или в Telegram — выберите в
            настройках.
          </p>
        </div>
        <div className="notifications__actions">
          {unread > 0 && (
            <Button variant="secondary" onClick={() => markRead.mutate(null)}>
              Прочитать все
            </Button>
          )}
          <Link className="btn btn--ghost" to="/settings/notifications">
            <span className="btn__label">
              <Settings size={16} strokeWidth={1.75} aria-hidden="true" />
              Настройки
            </span>
          </Link>
        </div>
      </div>

      <Card level="panel" className="notifications__panel">
        {query.isPending && <Skeleton height={240} />}
        {query.isError && (
          <ErrorState
            error={query.error instanceof ApiError ? query.error : new ApiError('unexpected', 'Не удалось загрузить уведомления.')}
            onRetry={() => void query.refetch()}
          />
        )}
        {query.isSuccess && items.length === 0 && (
          <EmptyState
            icon={<BellRing size={22} strokeWidth={1.75} />}
            title="Уведомлений пока нет"
            description="Здесь появятся новые заказы, ответы в переписке, оплаты и выплаты."
          />
        )}
        {items.length > 0 && (
          <ul className="notifications__list" aria-label={plural(items.length, { one: 'уведомление', few: 'уведомления', many: 'уведомлений' })}>
            {items.map((notification) => (
              <li key={notification.id}>
                <NotificationItem notification={notification} onOpen={(opened) => !opened.read && markRead.mutate([opened.id])} />
              </li>
            ))}
          </ul>
        )}
        {query.hasNextPage && (
          <Button
            variant="secondary"
            className="notifications__more"
            loading={query.isFetchingNextPage}
            loadingLabel="Загружаем"
            onClick={() => void query.fetchNextPage()}
          >
            Показать раньше
          </Button>
        )}
      </Card>
    </div>
  );
}
