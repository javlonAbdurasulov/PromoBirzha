import { zodResolver } from '@hookform/resolvers/zod';
import { useState } from 'react';
import { Controller, useForm } from 'react-hook-form';
import { z } from 'zod';
import { applyServerErrors } from '@/features/auth/serverErrors';
import { MAX_TOPICS, TOPIC_CODES } from '@/features/catalog/topics';
import { formatPhone } from '@/features/orders/orderText';
import { LANGUAGES } from '@/features/profile/languages';
import { profileApi } from '@/features/profile/profileApi';
import { ApiError } from '@/shared/api/problem';
import type { ContentLanguageCode, OwnBloggerProfile, TopicCode } from '@/shared/api/types';
import { Button, Card, Checkbox, FormAlert, TextArea, TextField, UnsavedMark, useToast, useUnsavedChanges } from '@/shared/ui';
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
  languages: z.array(z.string()),
  audience: z.string().trim().max(500, { error: 'Не длиннее 500 символов.' }),
  brands: z.string().trim().max(300, { error: 'Не длиннее 300 символов.' }),
  notAdvertising: z.string().trim().max(300, { error: 'Не длиннее 300 символов.' }),
  workStyle: z.string().trim().max(500, { error: 'Не длиннее 500 символов.' }),
});

type Form = z.infer<typeof schema>;

const FIELDS = ['displayName', 'niche', 'topics', 'city', 'phone', 'about', 'languages'] as const;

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
      languages: profile?.languages ?? [],
      audience: profile?.story?.audience ?? '',
      brands: profile?.story?.brands ?? '',
      notAdvertising: profile?.story?.notAdvertising ?? '',
      workStyle: profile?.story?.workStyle ?? '',
    },
    resetOptions: { keepDirtyValues: true },
  });

  useUnsavedChanges(isDirty);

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
        languages: form.languages as ContentLanguageCode[],
        story: {
          audience: form.audience || null,
          brands: form.brands || null,
          notAdvertising: form.notAdvertising || null,
          workStyle: form.workStyle || null,
        },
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
      <div className="form-title-row">
        <h2 id="profile-title">Анкета</h2>
        <UnsavedMark dirty={isDirty} />
      </div>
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
        <Controller
          control={control}
          name="languages"
          render={({ field }) => (
            <fieldset className="cabinet__checks">
              <legend>Язык контента</legend>
              <p className="cabinet__text">На каком языке ваши посты и видео. Заказчики ищут по нему в каталоге.</p>
              <div className="cabinet__checks-row">
                {LANGUAGES.map((language) => (
                  <Checkbox
                    key={language.code}
                    label={language.label}
                    checked={field.value.includes(language.code)}
                    onChange={(event) =>
                      field.onChange(
                        event.target.checked
                          ? LANGUAGES.map((l) => l.code).filter((code) => code === language.code || field.value.includes(code))
                          : field.value.filter((code) => code !== language.code),
                      )
                    }
                  />
                ))}
              </div>
            </fieldset>
          )}
        />
        <div className="cabinet__story">
          <h3 className="cabinet__story-title">О себе</h3>
          <p className="cabinet__text">Заказчик выбирает не только по цифрам. Заполните, что можете, — пустые блоки в профиле не видны.</p>
          <TextArea
            label="Кто я"
            hint="О себе и своём контенте: о чём пишете или снимаете, чем отличаетесь"
            maxLength={1000}
            error={errors.about?.message}
            {...register('about')}
          />
          <TextArea
            label="Моя аудитория"
            hint="Кто вас смотрит: возраст, города, интересы. Например: «Девушки 20–35, в основном Ташкент»"
            maxLength={500}
            error={errors.audience?.message}
            {...register('audience')}
          />
          <TextArea label="С кем работал" hint="Бренды и компании, которые у вас рекламировались" maxLength={300} error={errors.brands?.message} {...register('brands')} />
          <TextArea
            label="Что не рекламирую"
            hint="Например: ставки, алкоголь, финансовые пирамиды"
            maxLength={300}
            error={errors.notAdvertising?.message}
            {...register('notAdvertising')}
          />
          <TextArea
            label="Как работаю"
            hint="Сроки, согласование текста, сколько правок, что нужно от заказчика"
            maxLength={500}
            error={errors.workStyle?.message}
            {...register('workStyle')}
          />
        </div>
        <div className="form-save-row">
          <Button type="submit" loading={isSubmitting} loadingLabel="Сохраняем" disabled={profile !== null && !isDirty}>
            {profile ? 'Сохранить анкету' : 'Создать профиль'}
          </Button>
          {isDirty && <span className="unsaved-mark">Не забудьте сохранить</span>}
        </div>
      </form>
    </Card>
  );
}
