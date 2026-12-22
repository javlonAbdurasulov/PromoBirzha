import { zodResolver } from '@hookform/resolvers/zod';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { Link } from 'react-router';
import { z } from 'zod';
import { applyServerErrors } from '@/features/auth/serverErrors';
import { MediaUploader } from '@/features/files/MediaUploader';
import { formatPhone } from '@/features/orders/orderText';
import { groupDigits, minorToSums, sumsToMinor } from '@/features/profile/money';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import { TwoFactorNudge } from '@/pages/cabinet/TwoFactorNudge';
import { ApiError } from '@/shared/api/problem';
import type { CompanyProfile } from '@/shared/api/types';
import { initials } from '@/shared/lib/format';
import { Button, Card, EmptyState, ErrorState, FormAlert, Skeleton, TextArea, TextField, UnsavedMark, useBackState, useToast, useUnsavedChanges } from '@/shared/ui';
import '../blogger/cabinet.css';

const schema = z.object({
  name: z.string().trim().min(2, { error: 'От 2 до 120 символов.' }).max(120, { error: 'От 2 до 120 символов.' }),
  industry: z.string().trim().min(2, { error: 'Например: кафе и рестораны, онлайн-школа.' }).max(60, { error: 'Не длиннее 60 символов.' }),
  website: z.string().trim().max(200, { error: 'Не длиннее 200 символов.' }),
  city: z.string().trim().max(80, { error: 'Не длиннее 80 символов.' }),
  phone: z
    .string()
    .trim()
    .refine((value) => value === '' || /^(\+?998)?\d{9}$/.test(value.replace(/[\s()-]/g, '')), {
      error: 'Телефон в Узбекистане: +998 и 9 цифр.',
    }),
  about: z.string().trim().max(1000, { error: 'Не длиннее 1000 символов.' }),
  typicalBudget: z
    .string()
    .trim()
    .refine((value) => value === '' || sumsToMinor(value) !== null, { error: 'Целое число сумов больше нуля.' }),
});

type Form = z.infer<typeof schema>;

const FIELDS = ['name', 'industry', 'website', 'city', 'phone', 'about', 'typicalBudget'] as const;
const CURRENCY = 'UZS';

const toForm = (profile: CompanyProfile | null): Form => ({
  name: profile?.name ?? '',
  industry: profile?.industry ?? '',
  website: profile?.website ?? '',
  city: profile?.city ?? '',
  phone: profile?.phone ? formatPhone(profile.phone) : '',
  about: profile?.about ?? '',
  typicalBudget: profile?.typicalBudget ? groupDigits(minorToSums(profile.typicalBudget.amount)) : '',
});

/** Профиль компании: карточка, которую блогер видит в предложении сделки, и логотип. */
export function CompanyCabinetPage() {
  const back = useBackState('Профиль компании');
  const profile = useQuery({ queryKey: profileKeys.company, queryFn: profileApi.ownCompany });

  return (
    <div className="page cabinet">
      <div>
        <h1 className="page__title">{profile.data?.name ?? 'Профиль компании'}</h1>
        <p className="page__lead">
          По этой странице блогер решает, брать ли ваш заказ. Чем понятнее, тем охотнее соглашаются.
          {profile.data && (
            <>
              {' '}
              <Link to={`/companies/${profile.data.id}`} state={back}>Как видят блогеры</Link>
            </>
          )}
        </p>
      </div>
      {profile.isPending && <Skeleton height={320} />}
      {profile.isError && <LoadError error={profile.error} onRetry={() => void profile.refetch()} />}
      {profile.isSuccess && <CompanyForm profile={profile.data} />}
      {profile.isSuccess && profile.data && <LogoSection profile={profile.data} />}
      <TwoFactorNudge />
    </div>
  );
}

/** Реквизиты для чеков и документов: отдельный раздел — блогеры их не видят, для заказа они не нужны. */
export function CompanyRequisitesPage() {
  const profile = useQuery({ queryKey: profileKeys.company, queryFn: profileApi.ownCompany });

  return (
    <div className="page cabinet">
      <div>
        <h1 className="page__title">Реквизиты</h1>
        <p className="page__lead">Юридическое название и ИНН попадут в чеки и закрывающие документы. Блогеры их не видят.</p>
      </div>
      {profile.isPending && <Skeleton height={200} />}
      {profile.isError && <LoadError error={profile.error} onRetry={() => void profile.refetch()} />}
      {profile.isSuccess && !profile.data && (
        <EmptyState
          title="Сначала заполните профиль компании"
          description="Название и сфера — минимум, чтобы указать реквизиты."
          action={
            <Link className="btn btn--primary" to="/company">
              <span className="btn__label">Заполнить профиль</span>
            </Link>
          }
        />
      )}
      {profile.isSuccess && profile.data && <RequisitesSection profile={profile.data} />}
    </div>
  );
}

function LoadError({ error, onRetry }: { error: unknown; onRetry: () => void }) {
  return (
    <ErrorState error={error instanceof ApiError ? error : new ApiError('unexpected', 'Не удалось загрузить профиль.')} onRetry={onRetry} />
  );
}

function CompanyForm({ profile }: { profile: CompanyProfile | null }) {
  const toast = useToast();
  const queryClient = useQueryClient();
  const [formError, setFormError] = useState<{ text: string; conflict: boolean } | null>(null);
  const {
    register,
    handleSubmit,
    setError,
    setValue,
    reset,
    formState: { errors, isSubmitting, isDirty },
  } = useForm<Form>({
    resolver: zodResolver(schema),
    values: toForm(profile),
    resetOptions: { keepDirtyValues: true },
  });
  useUnsavedChanges(isDirty);

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    const budget = form.typicalBudget === '' ? null : sumsToMinor(form.typicalBudget);
    try {
      const saved = await profileApi.saveCompany({
        name: form.name,
        industry: form.industry,
        website: form.website || null,
        city: form.city || null,
        phone: form.phone || null,
        about: form.about || null,
        typicalBudget: budget ? { amount: budget, currency: CURRENCY } : null,
        version: profile?.version ?? null,
      });
      queryClient.setQueryData(profileKeys.company, saved);
      void queryClient.invalidateQueries({ queryKey: profileKeys.publicCompany(saved.id) });
      reset(toForm(saved));
      toast.show(profile ? 'Профиль сохранён.' : 'Профиль создан.', 'success');
    } catch (error) {
      const conflict = error instanceof ApiError && error.status === 409;
      setFormError({ text: conflict ? '' : applyServerErrors(error, setError, FIELDS) ?? '', conflict });
    }
  });

  const budgetField = register('typicalBudget');

  return (
    <Card className="cabinet__section" aria-labelledby="company-title">
      <div className="form-title-row">
        <h2 id="company-title">О компании</h2>
        <UnsavedMark dirty={isDirty} />
      </div>
      {formError?.conflict && (
        <FormAlert>
          <strong>Профиль изменили в другой вкладке.</strong>
          <span>Загрузите свежую версию — ваши правки в полях останутся.</span>
          <Button variant="secondary" onClick={() => void queryClient.invalidateQueries({ queryKey: profileKeys.company })}>
            Загрузить свежую версию
          </Button>
        </FormAlert>
      )}
      {formError && !formError.conflict && formError.text && <FormAlert>{formError.text}</FormAlert>}
      <form className="cabinet__form" onSubmit={onSubmit} noValidate>
        <div className="cabinet__grid">
          <TextField label="Название" autoComplete="organization" error={errors.name?.message} {...register('name')} />
          <TextField label="Сфера" hint="Чем занимаетесь, в двух-трёх словах" error={errors.industry?.message} {...register('industry')} />
          <TextField label="Сайт или соцсеть" hint="Необязательно" inputMode="url" error={errors.website?.message} {...register('website')} />
          <TextField label="Город" hint="Необязательно" error={errors.city?.message} {...register('city')} />
          <TextField
            label="Телефон для связи"
            hint="Нужен для заявок: блогер увидит его в заявке и сможет позвонить"
            type="tel"
            autoComplete="tel"
            inputMode="tel"
            placeholder="+998 90 123 45 67"
            error={errors.phone?.message}
            {...register('phone')}
          />
        </div>
        <TextArea label="Коротко о компании" hint="Необязательно, до 1000 символов" rows={4} error={errors.about?.message} {...register('about')} />
        <TextField
          label="Обычный бюджет на одну интеграцию, сум"
          hint="Необязательно. Блогерам проще откликнуться, когда понятен порядок суммы"
          inputMode="numeric"
          error={errors.typicalBudget?.message}
          {...budgetField}
          onChange={(event) => {
            setValue('typicalBudget', groupDigits(event.target.value), { shouldDirty: true, shouldValidate: Boolean(errors.typicalBudget) });
          }}
        />
        <div className="cabinet__actions form-save-row">
          <Button type="submit" loading={isSubmitting} loadingLabel="Сохраняем" disabled={profile !== null && !isDirty}>
            {profile ? 'Сохранить' : 'Создать профиль'}
          </Button>
          {isDirty && <span className="unsaved-mark">Не забудьте сохранить</span>}
        </div>
      </form>
    </Card>
  );
}

/** Логотип компании. Блогер видит его в заказе и на странице компании. */
function LogoSection({ profile }: { profile: CompanyProfile }) {
  const queryClient = useQueryClient();
  const toast = useToast();

  const save = async (fileId: string | null) => {
    queryClient.setQueryData(profileKeys.company, await profileApi.setLogo(fileId));
    void queryClient.invalidateQueries({ queryKey: profileKeys.publicCompany(profile.id) });
    toast.show(fileId ? 'Логотип обновлён.' : 'Логотип убран.', 'success');
  };

  return (
    <Card className="cabinet__section" aria-labelledby="logo-title">
      <h2 id="logo-title">Логотип</h2>
      <MediaUploader
        purpose="companyLogo"
        shape="square"
        title="Логотип компании"
        hint="Квадратная картинка на светлом фоне, без мелкого текста."
        currentUrl={profile.logoUrl ?? null}
        placeholder={<span className="avatar-placeholder">{initials(profile.name)}</span>}
        save={save}
      />
    </Card>
  );
}

const requisitesSchema = z.object({
  legalName: z
    .string()
    .trim()
    .refine((value) => value === '' || (value.length >= 2 && value.length <= 200), { error: 'От 2 до 200 символов.' }),
  tin: z
    .string()
    .transform((value) => value.replace(/\s/g, ''))
    .refine((value) => value === '' || /^\d{9}$/.test(value), { error: 'ИНН — 9 цифр.' }),
});

type RequisitesForm = z.input<typeof requisitesSchema>;

/** ИНН по-человечески: 309 876 543. */
const groupTin = (value: string) =>
  value
    .replace(/\D/g, '')
    .slice(0, 9)
    .replace(/(\d{3})(?=\d)/g, '$1 ');

/** Юридическое название и ИНН — для закрывающих документов. Чеки за пополнение приходят и без них. */
function RequisitesSection({ profile }: { profile: CompanyProfile }) {
  const toast = useToast();
  const queryClient = useQueryClient();
  const [formError, setFormError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    setError,
    setValue,
    reset,
    formState: { errors, isSubmitting, isDirty },
  } = useForm<RequisitesForm, unknown, z.output<typeof requisitesSchema>>({
    resolver: zodResolver(requisitesSchema),
    values: { legalName: profile.legalName ?? '', tin: groupTin(profile.tin ?? '') },
    resetOptions: { keepDirtyValues: true },
  });
  useUnsavedChanges(isDirty);

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    try {
      const saved = await profileApi.saveRequisites({ legalName: form.legalName || null, tin: form.tin || null });
      queryClient.setQueryData(profileKeys.company, saved);
      reset({ legalName: saved.legalName ?? '', tin: groupTin(saved.tin ?? '') });
      toast.show('Реквизиты сохранены.', 'success');
    } catch (error) {
      setFormError(applyServerErrors(error, setError, ['legalName', 'tin'] as const) ?? null);
    }
  });

  const tinField = register('tin');

  return (
    <Card className="cabinet__section" aria-labelledby="requisites-title">
      <div className="form-title-row">
        <h2 id="requisites-title">Для чеков и документов</h2>
        <UnsavedMark dirty={isDirty} />
      </div>
      <p className="cabinet__text">
        Нужны для актов и счетов-фактур. Блогеры их не видят. Электронный чек за пополнение приходит и без реквизитов.
      </p>
      {formError && <FormAlert>{formError}</FormAlert>}
      <form className="cabinet__form" onSubmit={onSubmit} noValidate>
        <div className="cabinet__grid">
          <TextField
            label="Юридическое название"
            hint="Как в свидетельстве: ООО «…», ИП …"
            autoComplete="organization"
            error={errors.legalName?.message}
            {...register('legalName')}
          />
          <TextField
            label="ИНН"
            hint="9 цифр"
            inputMode="numeric"
            error={errors.tin?.message}
            {...tinField}
            onChange={(event) => setValue('tin', groupTin(event.target.value), { shouldDirty: true, shouldValidate: Boolean(errors.tin) })}
          />
        </div>
        <div className="cabinet__actions form-save-row">
          <Button type="submit" loading={isSubmitting} loadingLabel="Сохраняем" disabled={!isDirty}>
            Сохранить реквизиты
          </Button>
          {isDirty && <span className="unsaved-mark">Не забудьте сохранить</span>}
        </div>
      </form>
    </Card>
  );
}
