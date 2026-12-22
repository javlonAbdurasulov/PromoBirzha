import { zodResolver } from '@hookform/resolvers/zod';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { Link, useNavigate } from 'react-router';
import { z } from 'zod';
import { applyServerErrors } from '@/features/auth/serverErrors';
import { isTopicCode, TOPICS } from '@/features/catalog/topics';
import { PLATFORMS } from '@/features/catalog/catalogFilters';
import { moneyFromSums } from '@/features/payments/paymentsApi';
import { addDays } from '@/features/profile/calendar';
import { formatLabel, PLATFORM_LABEL } from '@/features/profile/labels';
import { groupDigits, sumsToMinor } from '@/features/profile/money';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { taskKeys, tasksApi } from '@/features/tasks/tasksApi';
import { ApiError } from '@/shared/api/problem';
import type { AdFormatCode, AdTask, PlatformCode, TopicCode } from '@/shared/api/types';
import { todayInTashkent } from '@/shared/lib/date';
import { BackLink, Button, Card, FormAlert, Select, TextArea, TextField, UnsavedChangesGuard, useToast, useUnsavedChanges } from '@/shared/ui';
import './tasks.css';

const HORIZON_DAYS = 90;
const MAX_BLOGGERS = 20;
const FORMATS: Record<PlatformCode, AdFormatCode[]> = {
  telegram: ['post'],
  instagram: ['post', 'story', 'video'],
  tikTok: ['video'],
  youTube: ['video'],
};

const whole = (value: string, max: number) => /^\d+$/.test(value) && Number(value) >= 1 && Number(value) <= max;

const schema = z.object({
  title: z.string().trim().min(5, { error: 'Коротко, что рекламируете: от 5 символов.' }).max(120, { error: 'Не длиннее 120 символов.' }),
  brief: z.string().trim().min(20, { error: 'Опишите подробнее: от 20 символов.' }).max(2000, { error: 'Не длиннее 2000 символов.' }),
  topic: z.string().refine((value): boolean => isTopicCode(value), { error: 'Выберите тематику.' }),
  platform: z.enum(['telegram', 'instagram', 'tikTok', 'youTube']),
  format: z.enum(['post', 'story', 'video']),
  bloggersNeeded: z.string().trim().refine((value) => whole(value, MAX_BLOGGERS), { error: `От 1 до ${MAX_BLOGGERS}.` }),
  budget: z.string().trim().refine((value) => sumsToMinor(value) !== null, { error: 'Целое число сумов больше нуля.' }),
  publishBy: z
    .string()
    .refine((value) => /^\d{4}-\d{2}-\d{2}$/.test(value) && value >= todayInTashkent() && value <= addDays(todayInTashkent(), HORIZON_DAYS), {
      error: `Дата не раньше сегодняшней и не дальше ${HORIZON_DAYS} дней.`,
    }),
  keepDays: z.string().trim().refine((value) => value === '' || whole(value, 365), { error: 'От 1 до 365 или оставьте пустым.' }),
});

type Form = z.infer<typeof schema>;
const FIELDS = ['title', 'brief', 'topic', 'platform', 'format', 'bloggersNeeded', 'budget', 'publishBy', 'keepDays'] as const;

/** Новое задание. Деньги не списываются — об этом сказано у кнопки. */
export function TaskFormPage() {
  const navigate = useNavigate();
  const queryClient = useQueryClient();
  const toast = useToast();
  // Один ключ на попытку: повторное нажатие или обрыв связи не создадут второе задание.
  const [requestId] = useState(() => crypto.randomUUID());
  const [formError, setFormError] = useState<{ text: string; profile: boolean } | null>(null);
  const [created, setCreated] = useState<AdTask | null>(null);
  const market = useQuery({ queryKey: profileKeys.market, queryFn: profileApi.market, staleTime: Infinity });
  const {
    register,
    handleSubmit,
    setError,
    setValue,
    control,
    formState: { errors, isSubmitting, isDirty },
  } = useForm<Form>({
    resolver: zodResolver(schema),
    defaultValues: { title: '', brief: '', topic: '', platform: 'telegram', format: 'post', bloggersNeeded: '1', budget: '', publishBy: '', keepDays: '' },
  });
  const platform = useWatch({ control, name: 'platform' });
  const format = useWatch({ control, name: 'format' });
  useUnsavedChanges(isDirty && !created);

  // Уходим после того, как форма перестала считаться несохранённой, — иначе появится вопрос «Уйти без сохранения?».
  useEffect(() => {
    if (created) void navigate(`/tasks/${created.id}`, { replace: true });
  }, [created, navigate]);

  const platforms = PLATFORMS.filter((code) => market.data?.platforms.find((p) => p.code === code)?.adsAllowed ?? true);

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    try {
      const task = await tasksApi.create({
        requestId,
        title: form.title,
        brief: form.brief,
        topic: form.topic as TopicCode,
        platform: form.platform,
        format: form.format,
        bloggersNeeded: Number(form.bloggersNeeded),
        budget: moneyFromSums(form.budget),
        publishBy: form.publishBy,
        keepDays: form.keepDays === '' ? null : Number(form.keepDays),
      });
      queryClient.setQueryData(taskKeys.one(task.id), task);
      void queryClient.invalidateQueries({ queryKey: taskKeys.mine });
      toast.show('Задание размещено. Мы напишем, когда блогеры откликнутся.', 'success');
      setCreated(task);
    } catch (error) {
      const text = applyServerErrors(error, setError, FIELDS);
      const profile = error instanceof ApiError && (error.code === 'order.company_profile_required' || error.code === 'order.company_phone_required');
      setFormError(text ? { text, profile } : null);
    }
  });

  return (
    <div className="page task-form">
      <UnsavedChangesGuard />
      <BackLink to="/tasks" label="Задания" />
      <h1 className="page__title">Новое задание</h1>
      <Card>
        <form className="task-form__fields" onSubmit={onSubmit} noValidate>
          {formError && (
            <FormAlert>
              <span>{formError.text}</span>
              {formError.profile && <Link to="/company">Заполнить профиль компании</Link>}
            </FormAlert>
          )}
          <TextField
            label="Что рекламируете"
            hint="Например: открываем кафе в Ташкенте"
            maxLength={120}
            error={errors.title?.message}
            {...register('title')}
          />
          <TextArea
            label="Задача блогеру"
            hint="Что рассказать и показать, ссылки, промокод, чего нельзя говорить. Телефон не пишите: выбранный блогер увидит его в заказе"
            rows={6}
            maxLength={2000}
            error={errors.brief?.message}
            {...register('brief')}
          />
          <div className="task-form__grid">
            <Select
              label="Площадка"
              options={platforms.map((code) => ({ value: code, label: PLATFORM_LABEL[code] }))}
              error={errors.platform?.message}
              value={platform}
              onChange={(event) => {
                const next = event.target.value as PlatformCode;
                setValue('platform', next, { shouldDirty: true });
                if (!FORMATS[next].includes(format)) setValue('format', FORMATS[next][0] ?? 'post', { shouldDirty: true });
              }}
            />
            <Select
              label="Формат"
              options={FORMATS[platform].map((code) => ({ value: code, label: formatLabel(platform, code) }))}
              error={errors.format?.message}
              value={format}
              onChange={(event) => setValue('format', event.target.value as AdFormatCode, { shouldDirty: true })}
            />
            <Select
              label="Тематика"
              placeholder="Выберите тематику"
              options={TOPICS.map((topic) => ({ value: topic.code, label: topic.label }))}
              error={errors.topic?.message}
              {...register('topic')}
            />
            <TextField
              label="Сколько нужно блогеров"
              inputMode="numeric"
              error={errors.bloggersNeeded?.message}
              {...register('bloggersNeeded')}
            />
            <TextField
              label="Бюджет на всех, сум"
              hint="Ориентир: блогеры назовут свою цену"
              inputMode="numeric"
              error={errors.budget?.message}
              {...register('budget', {
                onChange: (event: { target: { value: string } }) => setValue('budget', groupDigits(event.target.value), { shouldDirty: true }),
              })}
            />
            <TextField
              label="Реклама должна выйти до"
              hint="До этого же дня принимаем отклики"
              type="date"
              min={todayInTashkent()}
              max={addDays(todayInTashkent(), HORIZON_DAYS)}
              error={errors.publishBy?.message}
              {...register('publishBy')}
            />
            <TextField
              label="Не удалять, дней"
              hint="Необязательно"
              inputMode="numeric"
              error={errors.keepDays?.message}
              {...register('keepDays')}
            />
          </div>
          <p className="tasks__note">
            Размещение бесплатное, сейчас деньги не списываются. Когда выберете блогера, его цена заморозится на вашем балансе до выхода рекламы.
          </p>
          <div>
            <Button type="submit" loading={isSubmitting} loadingLabel="Размещаем">
              Разместить задание
            </Button>
          </div>
        </form>
      </Card>
    </div>
  );
}
