import { useInfiniteQuery } from '@tanstack/react-query';
import { ScrollText } from 'lucide-react';
import { useState } from 'react';
import { Link } from 'react-router';
import { AUDIT_ACTION_TITLE, AUDIT_TARGET_TITLE, ROLE_TITLE_SHORT } from '@/entities/notification/notificationText';
import { auditKeys, notificationsApi, type AuditFilters } from '@/features/notifications/notificationsApi';
import { ApiError } from '@/shared/api/problem';
import type { AuditEntry } from '@/shared/api/types';
import { Button, Card, EmptyState, ErrorState, Select, Skeleton, TextField } from '@/shared/ui';
import './moderation.css';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';

const when = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'short', year: 'numeric', hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });

const ACTION_OPTIONS = Object.entries(AUDIT_ACTION_TITLE).map(([value, label]) => ({ value, label }));

/**
 * Журнал действий сотрудников: кто, когда и что сделал с деньгами, спорами и площадками.
 * Только для администратора; записи нельзя изменить или удалить — ни здесь, ни в базе.
 */
export function AuditJournal() {
  const [filters, setFilters] = useState<AuditFilters>({ action: '', from: '', to: '' });
  const badRange = filters.from !== '' && filters.to !== '' && filters.from > filters.to;
  const journal = useInfiniteQuery({
    queryKey: auditKeys.list(filters),
    queryFn: ({ pageParam }) => notificationsApi.audit(filters, pageParam),
    initialPageParam: null as string | null,
    getNextPageParam: (last) => (last.hasMore ? (last.items.at(-1)?.id ?? null) : null),
    enabled: !badRange,
  });
  const entries = journal.data?.pages.flatMap((page) => page.items) ?? [];
  const filtered = filters.action !== '' || filters.from !== '' || filters.to !== '';

  return (
    <Card className="moderation" role="region" aria-labelledby="audit-title">
      <div>
        <h2 id="audit-title">Журнал действий сотрудников</h2>
        <p className="moderation__text">
          Выплаты, решения по спорам, проверка площадок и сообщения модераторов. Записи нельзя изменить или удалить.
        </p>
      </div>

      <div className="audit__filters">
        <Select
          label="Действие"
          placeholder="Все действия"
          options={ACTION_OPTIONS}
          value={filters.action}
          onChange={(event) => setFilters((current) => ({ ...current, action: event.target.value }))}
        />
        <TextField
          label="С"
          type="date"
          value={filters.from}
          onChange={(event) => setFilters((current) => ({ ...current, from: event.target.value }))}
        />
        <TextField
          label="По"
          type="date"
          value={filters.to}
          error={badRange ? 'Дата «по» раньше даты «с».' : undefined}
          onChange={(event) => setFilters((current) => ({ ...current, to: event.target.value }))}
        />
      </div>

      {journal.isPending && !badRange && <Skeleton height={120} />}
      {journal.isError && (
        <ErrorState
          error={journal.error instanceof ApiError ? journal.error : new ApiError('unexpected', 'Не удалось загрузить журнал.')}
          onRetry={() => void journal.refetch()}
        />
      )}
      {journal.isSuccess && entries.length === 0 && (
        <EmptyState
          icon={<ScrollText size={22} strokeWidth={1.75} />}
          title={filtered ? 'За выбранное время таких действий нет' : 'Журнал пока пуст'}
          description={filtered ? 'Измените действие или даты.' : 'Первая запись появится, когда сотрудник проведёт выплату или решит спор.'}
          {...(filtered && {
            action: (
              <Button variant="secondary" onClick={() => setFilters({ action: '', from: '', to: '' })}>
                Сбросить фильтры
              </Button>
            ),
          })}
        />
      )}
      {entries.length > 0 && (
        <ol className="audit__list">
          {entries.map((entry) => (
            <AuditRow key={entry.id} entry={entry} />
          ))}
        </ol>
      )}
      {journal.hasNextPage && (
        <Button variant="secondary" loading={journal.isFetchingNextPage} loadingLabel="Загружаем" onClick={() => void journal.fetchNextPage()}>
          Показать раньше
        </Button>
      )}
    </Card>
  );
}

function AuditRow({ entry }: { entry: AuditEntry }) {
  const target = AUDIT_TARGET_TITLE[entry.targetType] ?? entry.targetType;
  const shortId = entry.targetId.slice(-8);
  const who = entry.actorEmail ?? (entry.actorUserId ? 'удалённый пользователь' : 'система');

  return (
    <li className="audit__row">
      <time className="audit__time" dateTime={entry.createdAt}>
        {when.format(new Date(entry.createdAt))}
      </time>
      <div className="audit__body">
        <p className="audit__action">{AUDIT_ACTION_TITLE[entry.action] ?? entry.action}</p>
        {entry.details && <p className="audit__details">{entry.details}</p>}
        <p className="audit__meta">
          {who} ({ROLE_TITLE_SHORT[entry.actorRole] ?? entry.actorRole})
          {entry.ipAddress && `, IP ${entry.ipAddress}`}
          {', '}
          {entry.targetType === 'order' ? (
            <Link to={`/admin/disputes/${entry.targetId}`} title={entry.targetId}>
              {target} …{shortId}
            </Link>
          ) : (
            <span title={entry.targetId}>
              {target} …{shortId}
            </span>
          )}
        </p>
      </div>
    </li>
  );
}
