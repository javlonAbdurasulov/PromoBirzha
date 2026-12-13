import { zodResolver } from '@hookform/resolvers/zod';
import { useState } from 'react';
import { Controller, useForm } from 'react-hook-form';
import { z } from 'zod';
import { applyServerErrors } from '@/features/auth/serverErrors';
import { MAX_TOPICS, TOPIC_CODES } from '@/features/catalog/topics';
import { formatPhone } from '@/features/orders/orderText';
import { profileApi } from '@/features/profile/profileApi';
import { ApiError } from '@/shared/api/problem';
import type { OwnBloggerProfile, TopicCode } from '@/shared/api/types';
import { Button, Card, FormAlert, TextArea, TextField, useToast } from '@/shared/ui';
import { TopicPicker } from './TopicPicker';
import { useProfileCache } from './useProfileCache';

const schema = z.object({
  displayName: z.string().trim().min(2, { error: 'От 2 до 80 символов.' }).max(80, { error: 'От 2 до 80 символов.' }),
  niche: z.string().trim().min(2, { error: 'Например: обзоры ресторанов Ташкента.' }).max(60, { error: 'Не длиннее 60 символов.' }),
  topics: z
    .array(z.string().refine((code) => TOPIC_CODES.includes(code as TopicCode)))
    .min(1, { error: 'Выберите хотя бы одну тематику — без неё вас не найдут в поиске.' })
    .max(MAX_TOPICS, { error: `Не больше ${MAX_TOPICS} тематик.` }),
  city: z.string().trim().max(80, { error: 'Не длиннее 80 символов.' }),
  phone: z
    .string()
    .trim()
    .refine((value) => value === '' || /^(\+?998)?\d{9}$/.test(value.replace(/[\s()-]/g, '')), {
      error: 'Телефон в Узбекистане: +998 и 9 цифр.',
    }),
  about: z.string().trim().max(1000, { error: 'Не длиннее 1000 символов.' }),
});

type Form = z.infer<typeof schema>;

const FIELDS = ['displayName', 'niche', 'topics', 'city', 'phone', 'about'] as const;

/** Анкета. Сохраняется с версией профиля: правка из другой вкладки не перезапишется молча. */
export function ProfileForm({ profile }: { profile: OwnBloggerProfile | null }) {
  const toast = useToast();
  const cache = useProfileCache();
  const [formError, setFormError] = useState<{ text: string; conflict: boolean } | null>(null);
  const {
    register,
    control,
    handleSubmit,
    setError,
    reset,
    formState: { errors, isSubmitting, isDirty },
  } = useForm<Form>({
    resolver: zodResolver(schema),
    values: {
      displayName: profile?.displayName ?? '',
      niche: profile?.niche ?? '',
      topics: profile?.topics ?? [],
      city: profile?.city ?? '',
      phone: profile?.phone ? formatPhone(profile.phone) : '',
      about: profile?.about ?? '',
    },
    resetOptions: { keepDirtyValues: true },
  });

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    try {
      const saved = await profileApi.saveBlogger({
        displayName: form.displayName,
        niche: form.niche,
        topics: form.topics as TopicCode[],
        city: form.city || null,
        phone: form.phone || null,
        about: form.about || null,
        version: profile?.version ?? null,
      });
      cache.setProfile(saved);
      reset(undefined, { keepValues: true });
      toast.show(profile ? 'Анкета сохранена.' : 'Профиль создан. Теперь добавьте площадки.', 'success');
    } catch (error) {
      if (error instanceof ApiError && error.code === 'profile.version_conflict') {
        setFormError({ text: error.message, conflict: true });
        return;
      }
      const text = applyServerErrors(error, setError, FIELDS);
      if (text) setFormError({ text, conflict: false });
    }
  });

  return (
    <Card className="cabinet__section" aria-labelledby="profile-title">
      <h2 id="profile-title">Анкета</h2>
      {formError && (
        <FormAlert>
          <span>{formError.text}</span>
          {formError.conflict && (
            <button
              type="button"
              className="auth-link"
              onClick={() => {
                setFormError(null);
                reset();
                void cache.reload();
              }}
            >
              Загрузить актуальную версию
            </button>
          )}
        </FormAlert>
      )}
      <form className="cabinet__form" onSubmit={onSubmit} noValidate>
        <div className="cabinet__grid">
          <TextField label="Имя или название блога" autoComplete="nickname" error={errors.displayName?.message} {...register('displayName')} />
          <TextField
            label="Заголовок профиля"
            hint="Своими словами и конкретно: «Обзоры ресторанов Ташкента» находят чаще, чем «Фуд-блогер»"
            error={errors.niche?.message}
            {...register('niche')}
          />
          <TextField label="Город" autoComplete="address-level2" error={errors.city?.message} {...register('city')} />
          <TextField
            label="Телефон для связи"
            hint="Необязательно. Нужен, если вы сами заказываете рекламу у других блогеров: они увидят его в заявке"
            type="tel"
            autoComplete="tel"
            inputMode="tel"
            placeholder="+998 90 123 45 67"
            error={errors.phone?.message}
            {...register('phone')}
          />
        </div>
        <Controller
          control={control}
          name="topics"
          render={({ field, fieldState }) => (
            <TopicPicker value={field.value as TopicCode[]} onChange={field.onChange} error={fieldState.error?.message} />
          )}
        />
        <TextArea
          label="О себе"
          hint="Кто ваша аудитория и какие рекламные интеграции у вас лучше всего работают"
          maxLength={1000}
          error={errors.about?.message}
          {...register('about')}
        />
        <div>
          <Button type="submit" loading={isSubmitting} loadingLabel="Сохраняем" disabled={profile !== null && !isDirty}>
            {profile ? 'Сохранить анкету' : 'Создать профиль'}
          </Button>
        </div>
      </form>
    </Card>
  );
}
