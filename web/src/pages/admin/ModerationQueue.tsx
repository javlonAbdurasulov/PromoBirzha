import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Check, ExternalLink, X } from 'lucide-react';
import { useState } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { PLATFORM_LABEL } from '@/features/profile/labels';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { ApiError } from '@/shared/api/problem';
import type { PendingOwnership } from '@/shared/api/types';
import { Button, Card, EmptyState, ErrorState, FormAlert, Modal, Skeleton, TextArea, useToast } from '@/shared/ui';
import './moderation.css';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';

const REASON_MAX = 300;
const requestedAt = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });

/**
 * Очередь подтверждения владения. Модератор открывает аккаунт, ищет код в описании
 * и решает. Автоматической проверки нет — это сознательно.
 */
export function ModerationQueue() {
  const toast = useToast();
  const queryClient = useQueryClient();
  const queue = useQuery({ queryKey: profileKeys.moderation, queryFn: profileApi.pendingOwnership });
  const [rejecting, setRejecting] = useState<PendingOwnership | null>(null);

  const drop = (channelId: string) =>
    queryClient.setQueryData<PendingOwnership[]>(profileKeys.moderation, (current) => current?.filter((item) => item.channelId !== channelId));

  const approve = useMutation({
    mutationFn: (item: PendingOwnership) => profileApi.approveOwnership(item.channelId),
    onSuccess: (_, item) => {
      drop(item.channelId);
      toast.show(`Подтверждено: ${PLATFORM_LABEL[item.platform]} @${item.handle}.`, 'success');
    },
    onError: (error) => toast.show(describeError(error), 'error'),
  });

  return (
    <Card className="moderation" aria-labelledby="moderation-title">
      <div>
        <h2 id="moderation-title">Подтверждение аккаунтов</h2>
        <p className="moderation__text">
          Откройте аккаунт и найдите код в описании. Код на месте — подтвердите. Нет кода или аккаунт чужой — отклоните и напишите
          блогеру, что исправить.
        </p>
      </div>

      {queue.isPending && <Skeleton height={120} />}
      {queue.isError && (
        <ErrorState
          error={queue.error instanceof ApiError ? queue.error : new ApiError('unexpected', 'Не удалось загрузить очередь.')}
          onRetry={() => void queue.refetch()}
        />
      )}
      {queue.isSuccess && queue.data.length === 0 && (
        <EmptyState title="Очередь пуста" description="Новые заявки появятся, когда блогеры разместят код и нажмут «Проверить»." />
      )}
      {queue.isSuccess && queue.data.length > 0 && (
        <ul className="moderation__list">
          {queue.data.map((item) => (
            <li key={item.channelId} className="moderation__item">
              <div className="moderation__who">
                <span className="moderation__platform">{PLATFORM_LABEL[item.platform]}</span>
                <a href={item.url} target="_blank" rel="noopener noreferrer" className="moderation__handle">
                  @{item.handle}
                  <ExternalLink size={14} strokeWidth={1.75} aria-hidden="true" />
                  <span className="visually-hidden"> (откроется в новой вкладке)</span>
                </a>
                <span className="moderation__text">
                  {item.displayName}, заявка {requestedAt.format(new Date(item.requestedAt))}
                </span>
              </div>
              <div className="moderation__code">
                <span className="moderation__text">Код в описании</span>
                <code>{item.code}</code>
              </div>
              <div className="moderation__actions">
                <Button
                  icon={<Check size={16} strokeWidth={1.75} />}
                  loading={approve.isPending && approve.variables.channelId === item.channelId}
                  loadingLabel="Подтверждаем"
                  onClick={() => approve.mutate(item)}
                  aria-label={`Подтвердить @${item.handle}`}
                >
                  Подтвердить
                </Button>
                <Button variant="secondary" icon={<X size={16} strokeWidth={1.75} />} onClick={() => setRejecting(item)} aria-label={`Отклонить @${item.handle}`}>
                  Отклонить
                </Button>
              </div>
            </li>
          ))}
        </ul>
      )}

      {rejecting && (
        <RejectDialog
          item={rejecting}
          onClose={() => setRejecting(null)}
          onRejected={() => {
            drop(rejecting.channelId);
            toast.show(`Отклонено: @${rejecting.handle}. Блогер увидит причину.`, 'success');
            setRejecting(null);
          }}
        />
      )}
    </Card>
  );
}

function RejectDialog({ item, onClose, onRejected }: { item: PendingOwnership; onClose: () => void; onRejected: () => void }) {
  const [reason, setReason] = useState('');
  const [fieldError, setFieldError] = useState<string | null>(null);
  const reject = useMutation({
    mutationFn: () => profileApi.rejectOwnership(item.channelId, reason.trim()),
    onSuccess: onRejected,
  });

  const submit = () => {
    if (reason.trim().length < 5) {
      setFieldError('Напишите блогеру, что не так: например, «кода нет в описании».');
      return;
    }
    setFieldError(null);
    reject.mutate();
  };

  return (
    <Modal
      open
      title={`Отклонить @${item.handle}?`}
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Отмена
          </Button>
          <Button variant="danger" loading={reject.isPending} loadingLabel="Отклоняем" onClick={submit}>
            Отклонить
          </Button>
        </>
      }
    >
      {reject.isError && <FormAlert>{describeError(reject.error)}</FormAlert>}
      <TextArea
        label="Причина для блогера"
        hint={`Её увидит блогер. До ${REASON_MAX} символов`}
        rows={3}
        maxLength={REASON_MAX}
        value={reason}
        error={fieldError ?? undefined}
        onChange={(event) => setReason(event.target.value)}
      />
    </Modal>
  );
}
