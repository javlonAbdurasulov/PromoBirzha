import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Check, ExternalLink, X } from 'lucide-react';
import { useState, type FormEvent } from 'react';
import { describeError } from '@/features/auth/serverErrors';
import { Attachments } from '@/features/files/Attachments';
import { audienceLines } from '@/features/profile/audience';
import { PLATFORM_LABEL, STATS_PERIODS } from '@/features/profile/labels';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { ApiError } from '@/shared/api/problem';
import { toNumber } from '@/shared/api/required';
import type { ChannelStats, PendingStatsReview, StatsReview } from '@/shared/api/types';
import { Button, Card, EmptyState, ErrorState, FormAlert, Modal, Select, Skeleton, TextArea, TextField, useToast } from '@/shared/ui';
import './moderation.css';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';

const REASON_MAX = 300;
const submittedAt = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', hour: '2-digit', minute: '2-digit', timeZone: PLATFORM_TIME_ZONE });
const numberFormat = new Intl.NumberFormat('ru-RU');

type Numbers = Pick<StatsReview, 'subscribers' | 'averageViews' | 'statsPeriodDays' | 'statsPostsCount'>;

const ROWS: { key: keyof Numbers; label: string; unit?: string }[] = [
  { key: 'subscribers', label: 'Подписчики' },
  { key: 'averageViews', label: 'Средние просмотры' },
  { key: 'statsPeriodDays', label: 'Период', unit: 'дн.' },
  { key: 'statsPostsCount', label: 'Публикаций' },
];

function show(value: number | string | null | undefined, unit?: string): string {
  const number = toNumber(value);
  if (number === null) return '—';
  return unit ? `${numberFormat.format(number)} ${unit}` : numberFormat.format(number);
}

/**
 * Очередь проверки охватов. Модератор смотрит скриншоты и запись экрана, сверяет с заявленным
 * и подтверждает цифры, которые видит сам (может поправить), или отклоняет с причиной для блогера.
 */
export function StatsReviewQueue() {
  const toast = useToast();
  const queryClient = useQueryClient();
  const queue = useQuery({ queryKey: profileKeys.statsModeration, queryFn: profileApi.pendingStatsReviews });
  const [approving, setApproving] = useState<PendingStatsReview | null>(null);
  const [rejecting, setRejecting] = useState<PendingStatsReview | null>(null);

  const drop = (reviewId: string) =>
    queryClient.setQueryData<PendingStatsReview[]>(profileKeys.statsModeration, (current) => current?.filter((item) => item.review.id !== reviewId));

  return (
    <Card className="moderation" aria-labelledby="stats-moderation-title">
      <div>
        <h2 id="stats-moderation-title">Проверка охватов</h2>
        <p className="moderation__text">
          Сверьте цифры со скриншотами и записью экрана. Подтверждайте то, что видите сами: если на скриншотах другие цифры —
          поправьте их перед подтверждением. Не видно периода или чужой аккаунт — отклоните и напишите блогеру, что прислать.
        </p>
      </div>

      {queue.isPending && <Skeleton height={160} />}
      {queue.isError && (
        <ErrorState
          error={queue.error instanceof ApiError ? queue.error : new ApiError('unexpected', 'Не удалось загрузить очередь.')}
          onRetry={() => void queue.refetch()}
        />
      )}
      {queue.isSuccess && queue.data.length === 0 && (
        <EmptyState title="Заявок на проверку охватов нет" description="Они появятся, когда блогеры пришлют скриншоты статистики." />
      )}
      {queue.isSuccess && queue.data.length > 0 && (
        <ul className="moderation__list">
          {queue.data.map((item) => (
            <li key={item.review.id} className="stats-review">
              <div className="stats-review__head">
                <div className="moderation__who">
                  <span className="moderation__platform">{PLATFORM_LABEL[item.platform]}</span>
                  <a href={item.url} target="_blank" rel="noopener noreferrer" className="moderation__handle">
                    @{item.handle}
                    <ExternalLink size={14} strokeWidth={1.75} aria-hidden="true" />
                    <span className="visually-hidden"> (откроется в новой вкладке)</span>
                  </a>
                  <span className="moderation__text">
                    {item.displayName}, отправлено {submittedAt.format(new Date(item.review.createdAt))}
                  </span>
                </div>
                <div className="moderation__actions">
                  <Button icon={<Check size={16} strokeWidth={1.75} />} onClick={() => setApproving(item)} aria-label={`Подтвердить охваты @${item.handle}`}>
                    Подтвердить
                  </Button>
                  <Button variant="secondary" icon={<X size={16} strokeWidth={1.75} />} onClick={() => setRejecting(item)} aria-label={`Отклонить охваты @${item.handle}`}>
                    Отклонить
                  </Button>
                </div>
              </div>

              <Comparison current={item.current} claimed={item.review} handle={item.handle} />
              {item.review.note && (
                <p className="stats-review__note">
                  <span className="moderation__platform">Пояснение блогера</span>
                  {item.review.note}
                </p>
              )}
              {item.review.audience && (
                <div className="stats-review__note">
                  <span className="moderation__platform">Аудитория — сверьте со скриншотами; при подтверждении она станет «по скриншотам»</span>
                  <dl className="audience-lines">
                    {audienceLines(item.review.audience).map((line) => (
                      <div key={line.label}>
                        <dt>{line.label}</dt>
                        <dd>{line.value}</dd>
                      </div>
                    ))}
                  </dl>
                </div>
              )}
              <Attachments files={item.review.files} className="stats-review__files" />
            </li>
          ))}
        </ul>
      )}

      {approving && (
        <ApproveDialog
          item={approving}
          onClose={() => setApproving(null)}
          onApproved={() => {
            drop(approving.review.id);
            toast.show(`Охваты @${approving.handle} подтверждены.`, 'success');
            setApproving(null);
          }}
        />
      )}
      {rejecting && (
        <RejectDialog
          item={rejecting}
          onClose={() => setRejecting(null)}
          onRejected={() => {
            drop(rejecting.review.id);
            toast.show(`Отклонено: @${rejecting.handle}. Блогер увидит причину.`, 'success');
            setRejecting(null);
          }}
        />
      )}
    </Card>
  );
}

/** Сейчас в профиле и заявлено — рядом; отличия выделены, чтобы модератор видел, что именно подтверждает. */
function Comparison({ current, claimed, handle }: { current: ChannelStats; claimed: Numbers; handle: string }) {
  return (
    <table className="stats-compare">
      <caption className="visually-hidden">Цифры @{handle}: в профиле и заявленные</caption>
      <thead>
        <tr>
          <th scope="col" />
          <th scope="col">Сейчас в профиле</th>
          <th scope="col">Заявлено</th>
        </tr>
      </thead>
      <tbody>
        {ROWS.map((row) => {
          const changed = toNumber(current[row.key]) !== toNumber(claimed[row.key]);
          return (
            <tr key={row.key}>
              <th scope="row">{row.label}</th>
              <td>{show(current[row.key], row.unit)}</td>
              <td className={changed ? 'stats-compare__changed' : undefined}>
                {show(claimed[row.key], row.unit)}
                {changed && <span className="visually-hidden"> (изменилось)</span>}
              </td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

const digits = (value: string) => /^\d{1,10}$/.test(value.trim());

function ApproveDialog({ item, onClose, onApproved }: { item: PendingStatsReview; onClose: () => void; onApproved: () => void }) {
  const text = (value: number | string | null) => (toNumber(value) ?? '').toString();
  const [form, setForm] = useState({
    subscribers: text(item.review.subscribers),
    averageViews: text(item.review.averageViews),
    statsPeriodDays: text(item.review.statsPeriodDays) || '30',
    statsPostsCount: text(item.review.statsPostsCount),
  });
  const [errors, setErrors] = useState<Partial<Record<keyof typeof form, string>>>({});
  const approve = useMutation({
    mutationFn: () =>
      profileApi.approveStatsReview(item.review.id, {
        subscribers: Number(form.subscribers),
        averageViews: Number(form.averageViews),
        statsPeriodDays: Number(form.statsPeriodDays),
        statsPostsCount: Number(form.statsPostsCount),
      }),
    onSuccess: onApproved,
  });

  const submit = (event?: FormEvent) => {
    event?.preventDefault();
    const found: typeof errors = {};
    if (!digits(form.subscribers)) found.subscribers = 'Только цифры.';
    if (!digits(form.averageViews)) found.averageViews = 'Только цифры.';
    if (!digits(form.statsPostsCount) || Number(form.statsPostsCount) < 1) found.statsPostsCount = 'Хотя бы одна публикация.';
    setErrors(found);
    if (Object.keys(found).length === 0) approve.mutate();
  };

  const field = (key: keyof typeof form) => ({
    value: form[key],
    onChange: (event: { target: { value: string } }) => setForm((current) => ({ ...current, [key]: event.target.value })),
  });

  return (
    <Modal
      open
      title={`Подтвердить охваты @${item.handle}`}
      onClose={onClose}
      actions={
        <>
          <Button variant="secondary" onClick={onClose}>
            Отмена
          </Button>
          <Button type="submit" form="stats-approve-form" loading={approve.isPending} loadingLabel="Подтверждаем">
            Подтвердить
          </Button>
        </>
      }
    >
      <form id="stats-approve-form" className="stats-approve" onSubmit={submit} noValidate>
        <p className="moderation__text">Цифры, которые вы видите на скриншотах. Их увидят заказчики с отметкой «по скриншотам».</p>
        {approve.isError && <FormAlert>{describeError(approve.error)}</FormAlert>}
        <TextField label="Подписчики" inputMode="numeric" error={errors.subscribers} {...field('subscribers')} />
        <TextField label="Средние просмотры" inputMode="numeric" error={errors.averageViews} {...field('averageViews')} />
        <Select
          label="За период"
          options={STATS_PERIODS.map((days) => ({ value: String(days), label: `${days} дней` }))}
          {...field('statsPeriodDays')}
        />
        <TextField label="По скольким публикациям" inputMode="numeric" error={errors.statsPostsCount} {...field('statsPostsCount')} />
      </form>
    </Modal>
  );
}

function RejectDialog({ item, onClose, onRejected }: { item: PendingStatsReview; onClose: () => void; onRejected: () => void }) {
  const [reason, setReason] = useState('');
  const [fieldError, setFieldError] = useState<string | null>(null);
  const reject = useMutation({
    mutationFn: () => profileApi.rejectStatsReview(item.review.id, reason.trim()),
    onSuccess: onRejected,
  });

  const submit = () => {
    if (reason.trim().length < 5) {
      setFieldError('Напишите блогеру, что не так: например, «на скриншоте не виден период».');
      return;
    }
    setFieldError(null);
    reject.mutate();
  };

  return (
    <Modal
      open
      title={`Отклонить охваты @${item.handle}?`}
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
