import { zodResolver } from '@hookform/resolvers/zod';
import { Clock3, Image as ImageIcon } from 'lucide-react';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { z } from 'zod';
import { applyServerErrors } from '@/features/auth/serverErrors';
import { DropZone } from '@/features/files/DropZone';
import { MAX_STATS_FILES } from '@/features/files/filePolicy';
import { UploadList } from '@/features/files/UploadList';
import { useUploads } from '@/features/files/useUploads';
import { STATS_PERIODS } from '@/features/profile/labels';
import { profileApi } from '@/features/profile/profileApi';
import { toNumber } from '@/shared/api/required';
import type { OwnChannel } from '@/shared/api/types';
import { plural } from '@/shared/lib/format';
import { Button, Checkbox, FormAlert, Select, TextArea, TextField, useToast } from '@/shared/ui';
import { useProfileCache } from './useProfileCache';
import { PLATFORM_TIME_ZONE } from '@/shared/lib/date';

const FILES = { one: 'файл', few: 'файла', many: 'файлов' };
const NOTE_MAX = 500;
const dateFormat = new Intl.DateTimeFormat('ru-RU', { day: 'numeric', month: 'long', timeZone: PLATFORM_TIME_ZONE });

const count = z.string().trim().regex(/^\d{1,10}$/, { error: 'Только цифры, без пробелов.' });

const schema = z.object({
  subscribers: count,
  averageViews: count,
  statsPeriodDays: z.string().min(1),
  statsPostsCount: count.refine((value) => Number(value) >= 1, { error: 'Хотя бы одна публикация.' }),
  note: z.string().max(NOTE_MAX, { error: `Не длиннее ${NOTE_MAX} символов.` }),
});

type Form = z.infer<typeof schema>;

const FIELDS = ['subscribers', 'averageViews', 'statsPeriodDays', 'statsPostsCount', 'note'] as const;
const text = (value: number | string | null | undefined) => (toNumber(value) ?? '').toString();

/**
 * Охваты «по скриншотам»: блогер присылает скриншоты статистики или запись экрана, модератор сверяет цифры.
 * Только для аккаунта, который уже подтверждён как свой: иначе скриншоты могут быть чужими.
 */
export function StatsProof({ channel }: { channel: OwnChannel }) {
  const [open, setOpen] = useState(false);
  const review = channel.latestStatsReview ?? null;

  if (channel.ownership.status !== 'verified') {
    return (
      <p className="stats-proof stats-proof--muted">
        Подтвердить охваты скриншотами можно после того, как модератор подтвердит, что аккаунт ваш.
      </p>
    );
  }

  if (open) return <StatsProofForm channel={channel} onDone={() => setOpen(false)} />;

  if (review?.status === 'pending') {
    return (
      <p className="stats-proof stats-proof--pending">
        <Clock3 size={18} strokeWidth={1.75} aria-hidden="true" />
        <span>
          Охваты на проверке у модератора: {plural(review.files.length, FILES)}, отправлено {dateFormat.format(new Date(review.createdAt))}.
          Пока идёт проверка, заказчики видят прежние цифры.
        </span>
      </p>
    );
  }

  return (
    <div className="stats-proof">
      {review?.status === 'rejected' && (
        <FormAlert>
          <strong>Модератор не подтвердил охваты.</strong>
          {review.rejectReason && <span>{review.rejectReason}</span>}
        </FormAlert>
      )}
      <p className="stats-proof__text">
        {review?.status === 'approved' && review.reviewedAt
          ? `Охваты подтверждены по скриншотам ${dateFormat.format(new Date(review.reviewedAt))}. Цифры изменились — отправьте новые.`
          : 'Покажите заказчикам, что цифры настоящие: пришлите скриншоты статистики или запись экрана. Модератор сверит, и у охвата появится отметка «по скриншотам».'}
      </p>
      <div>
        <Button variant="secondary" icon={<ImageIcon size={16} strokeWidth={1.75} />} onClick={() => setOpen(true)}>
          {review?.status === 'rejected' ? 'Отправить заново' : review?.status === 'approved' ? 'Обновить охваты' : 'Подтвердить охваты скриншотами'}
        </Button>
      </div>
    </div>
  );
}

function StatsProofForm({ channel, onDone }: { channel: OwnChannel; onDone: () => void }) {
  const toast = useToast();
  const cache = useProfileCache();
  const [formError, setFormError] = useState<string | null>(null);
  const [filesError, setFilesError] = useState<string | null>(null);
  // Аудитория со слов блогера — можно сверить в той же заявке (ADR 0030).
  const declaredAudience = channel.audience?.level === 'declared' ? channel.audience.audience : null;
  const [withAudience, setWithAudience] = useState(declaredAudience !== null);
  const uploads = useUploads('statsProof', { max: MAX_STATS_FILES, onInvalid: setFilesError });
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<Form>({
    resolver: zodResolver(schema),
    defaultValues: {
      subscribers: text(channel.stats.subscribers),
      averageViews: text(channel.stats.averageViews),
      statsPeriodDays: text(channel.stats.statsPeriodDays) || '30',
      statsPostsCount: text(channel.stats.statsPostsCount),
      note: '',
    },
  });

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    if (uploads.busy) {
      setFilesError('Дождитесь, пока файлы загрузятся и пройдут проверку.');
      return;
    }
    if (uploads.blocked) {
      setFilesError('Уберите файлы, которые не загрузились, или загрузите их заново.');
      return;
    }
    if (uploads.readyIds.length === 0) {
      setFilesError('Добавьте хотя бы один скриншот статистики или запись экрана.');
      return;
    }
    setFilesError(null);
    try {
      const review = await profileApi.submitStatsReview(channel.id, {
        subscribers: Number(form.subscribers),
        averageViews: Number(form.averageViews),
        statsPeriodDays: Number(form.statsPeriodDays),
        statsPostsCount: Number(form.statsPostsCount),
        fileIds: uploads.readyIds,
        note: form.note.trim() || null,
        audience: withAudience ? declaredAudience : null,
      });
      cache.setChannel({ ...channel, latestStatsReview: review });
      uploads.clear();
      toast.show('Отправили на проверку. Модератор сверит цифры со скриншотами.', 'success');
      onDone();
    } catch (error) {
      setFormError(applyServerErrors(error, setError, FIELDS));
    }
  });

  const titleId = `stats-proof-${channel.id}`;

  return (
    <form className="stats-proof stats-proof--form" onSubmit={onSubmit} noValidate aria-labelledby={titleId}>
      <h3 id={titleId} className="stats-proof__title">
        Подтвердить охваты скриншотами
      </h3>
      <p className="stats-proof__text">
        Подойдут скриншоты из статистики площадки, где видны подписчики и просмотры публикаций за период, или запись экрана, как вы её
        открываете. Модератор подтвердит цифры, которые увидит, — если на скриншотах другие, поправит их.
      </p>
      {formError && <FormAlert>{formError}</FormAlert>}
      <div className="cabinet__grid stats-proof__numbers">
        <TextField label="Подписчики" inputMode="numeric" error={errors.subscribers?.message} {...register('subscribers')} />
        <TextField label="Средние просмотры" inputMode="numeric" error={errors.averageViews?.message} {...register('averageViews')} />
        <Select
          label="За период"
          options={STATS_PERIODS.map((days) => ({ value: String(days), label: `${days} дней` }))}
          error={errors.statsPeriodDays?.message}
          {...register('statsPeriodDays')}
        />
        <TextField label="По скольким публикациям" inputMode="numeric" error={errors.statsPostsCount?.message} {...register('statsPostsCount')} />
      </div>

      <DropZone purpose="statsProof" onFiles={(files) => { setFilesError(null); uploads.add(files); }} label="Выбрать скриншоты или видео">
        <p className="stats-proof__label">Скриншоты и запись экрана, до {MAX_STATS_FILES} файлов</p>
      </DropZone>
      {filesError && (
        <p className="field__error" role="alert">
          {filesError}
        </p>
      )}
      <UploadList uploads={uploads} label="Файлы для проверки" />

      {declaredAudience && (
        <Checkbox
          label="На скриншотах видна и аудитория (пол, возраст, города) — пусть модератор сверит и её"
          checked={withAudience}
          onChange={(event) => setWithAudience(event.currentTarget.checked)}
        />
      )}

      <TextArea
        label="Пояснение для модератора"
        hint={`Необязательно. Например, где на записи видно период. До ${NOTE_MAX} символов`}
        rows={2}
        maxLength={NOTE_MAX}
        error={errors.note?.message}
        {...register('note')}
      />
      <div className="stats-proof__actions">
        <Button type="submit" loading={isSubmitting} loadingLabel="Отправляем">
          Отправить на проверку
        </Button>
        <Button
          variant="secondary"
          onClick={() => {
            uploads.clear();
            onDone();
          }}
        >
          Отмена
        </Button>
      </div>
    </form>
  );
}
