import { zodResolver } from '@hookform/resolvers/zod';
import { useQuery } from '@tanstack/react-query';
import { CircleAlert } from 'lucide-react';
import { useState } from 'react';
import { useForm, useWatch } from 'react-hook-form';
import { Link, useNavigate, useSearchParams } from 'react-router';
import type { z } from 'zod';
import { authApi } from '@/features/auth/authApi';
import { describeEdition, legalKeys } from '@/features/auth/edition';
import { GOOGLE_NOTES, useGoogleEnabled, type StartGoogle } from '@/features/auth/google';
import { PASSWORD_MIN, registerSchema } from '@/features/auth/schemas';
import { applyServerErrors } from '@/features/auth/serverErrors';
import { ApiError } from '@/shared/api/problem';
import { Button, Checkbox, ErrorState, FormAlert, Skeleton, TextField } from '@/shared/ui';
import { AuthLayout } from './AuthLayout';
import { GoogleButton } from './GoogleButton';

type RegisterForm = z.input<typeof registerSchema>;

const NEXT_STEPS = {
  blogger: [
    { title: 'Подтверждаете почту', text: 'Откройте ссылку из письма — она действует сутки.' },
    { title: 'Заполняете профиль', text: 'Площадки, тематика, цены за форматы и свободные даты.' },
    { title: 'Подтверждаете охваты', text: 'Скриншоты статистики. После проверки у профиля появится отметка «проверено платформой».' },
  ],
  company: [
    { title: 'Подтверждаете почту', text: 'Откройте ссылку из письма — она действует сутки.' },
    { title: 'Указываете компанию', text: 'Название и реквизиты понадобятся для договора и оплаты.' },
    { title: 'Выбираете блогера и дату', text: 'Деньги хранятся на платформе, пока реклама не выйдет.' },
  ],
} as const;

const EITHER_WAY = { title: 'Подтверждаете почту', text: 'Откройте ссылку из письма. Вошли через Google — этого шага нет.' };

export function RegisterPage() {
  const navigate = useNavigate();
  // С главной приходят с ?as=company или ?as=blogger — роль уже выбрана.
  const [params] = useSearchParams();
  const preselected = params.get('as') === 'company' ? 'company' : 'blogger';
  const [formError, setFormError] = useState<string | null>(null);
  const google = useGoogleEnabled();
  const returned = GOOGLE_NOTES[params.get('google') ?? ''];
  const legal = useQuery({ queryKey: legalKeys.versions, queryFn: authApi.legalVersions, staleTime: Infinity });

  const {
    register,
    handleSubmit,
    setError,
    getValues,
    trigger,
    control,
    formState: { errors, isSubmitting },
  } = useForm<RegisterForm, unknown, z.output<typeof registerSchema>>({
    resolver: zodResolver(registerSchema),
    defaultValues: { accountType: preselected, email: '', password: '', acceptTerms: false, acceptPrivacy: false, acceptMarketing: false },
  });
  const accountType = useWatch({ control, name: 'accountType' });

  const onSubmit = handleSubmit(async (form) => {
    if (!legal.data) return;
    setFormError(null);
    try {
      await authApi.register({
        email: form.email,
        password: form.password,
        accountType: form.accountType,
        acceptedTermsVersion: legal.data.termsVersion,
        acceptedPrivacyVersion: legal.data.privacyVersion,
        acceptMarketing: form.acceptMarketing,
      });
      await navigate('/register/check-email', { state: { email: form.email } });
    } catch (error) {
      if (error instanceof ApiError && (error.fieldErrors['acceptedTermsVersion'] || error.fieldErrors['acceptedPrivacyVersion'])) {
        // Документы обновились, пока форма была открыта: подтянем новые версии, человек примет их заново.
        await legal.refetch();
        setFormError('Документы обновились. Ознакомьтесь с новой версией и подтвердите согласие ещё раз.');
        return;
      }
      setFormError(applyServerErrors(error, setError, ['email', 'password', 'accountType']));
    }
  });

  // Роль и согласия нужны до ухода к Google: аккаунт создаётся сразу по возвращении.
  const prepareGoogle = async (): Promise<StartGoogle | null> => {
    if (!(await trigger(['accountType', 'acceptTerms', 'acceptPrivacy'], { shouldFocus: true })) || !legal.data) return null;
    const form = getValues();
    return {
      accountType: form.accountType === 'company' ? 'company' : 'blogger',
      acceptedTermsVersion: legal.data.termsVersion,
      acceptedPrivacyVersion: legal.data.privacyVersion,
      acceptMarketing: form.acceptMarketing ?? false,
      returnTo: params.get('returnTo'),
    };
  };

  const steps = NEXT_STEPS[accountType === 'company' ? 'company' : 'blogger'];

  const consents = (
    <>
      {legal.isPending && <Skeleton height={64} />}
      {legal.isError && (
        <ErrorState
          title="Не удалось загрузить документы"
          error={legal.error instanceof ApiError ? legal.error : new ApiError('unexpected', 'Не удалось загрузить документы.')}
          onRetry={() => void legal.refetch()}
        />
      )}
      {legal.data && (
        <div className="consents">
          <Checkbox
            label={
              <>
                Принимаю{' '}
                <a href="/legal/terms" target="_blank" rel="noopener">
                  пользовательское соглашение
                </a>{' '}
                (редакция {describeEdition(legal.data.termsVersion)})
              </>
            }
            error={errors.acceptTerms?.message}
            {...register('acceptTerms')}
          />
          <Checkbox
            label={
              <>
                Согласен на обработку персональных данных по{' '}
                <a href="/legal/privacy" target="_blank" rel="noopener">
                  политике
                </a>{' '}
                (редакция {describeEdition(legal.data.privacyVersion)})
              </>
            }
            error={errors.acceptPrivacy?.message}
            {...register('acceptPrivacy')}
          />
          <Checkbox label="Присылать новости и подборки заказов на почту (по желанию)" {...register('acceptMarketing')} />
        </div>
      )}
    </>
  );

  return (
    <AuthLayout
      title="Регистрация"
      aside={
        <>
          <h2>Что будет дальше</h2>
          <ol className="steps">
            {(google ? [EITHER_WAY, ...steps.slice(1)] : steps).map((step) => (
              <li key={step.title}>
                <div>
                  <strong>{step.title}</strong>
                  <span>{step.text}</span>
                </div>
              </li>
            ))}
          </ol>
        </>
      }
    >
      {formError ? <FormAlert>{formError}</FormAlert> : returned && <FormAlert tone="success">{returned}</FormAlert>}
      <form className="auth__form" onSubmit={onSubmit} noValidate>
        <fieldset className="choice">
          <legend>Кто вы</legend>
          <label className="choice__option">
            <input type="radio" value="blogger" {...register('accountType')} />
            <span className="choice__name">Блогер</span>
            <span className="choice__hint">Продаю рекламу в своих каналах</span>
          </label>
          <label className="choice__option">
            <input type="radio" value="company" {...register('accountType')} />
            <span className="choice__name">Компания</span>
            <span className="choice__hint">Заказываю рекламу у блогеров</span>
          </label>
          {errors.accountType?.message && (
            <span className="field__error choice__error" role="alert">
              <CircleAlert size={16} strokeWidth={1.75} aria-hidden="true" />
              {errors.accountType.message}
            </span>
          )}
        </fieldset>

        {google && (
          <>
            {consents}
            <GoogleButton prepare={prepareGoogle} onError={setFormError} />
            <p className="auth__or">или по почте</p>
          </>
        )}

        <TextField label="Почта" type="email" autoComplete="email" inputMode="email" error={errors.email?.message} {...register('email')} />
        <TextField
          label="Пароль"
          type="password"
          autoComplete="new-password"
          hint={`Не короче ${PASSWORD_MIN} символов. Удобно взять фразу из нескольких слов.`}
          error={errors.password?.message}
          {...register('password')}
        />

        {!google && consents}

        <Button type="submit" fullWidth loading={isSubmitting} loadingLabel="Создаём аккаунт" disabled={!legal.data}>
          Создать аккаунт
        </Button>
      </form>
      <div className="auth__links">
        <span>
          Уже есть аккаунт? <Link to="/login">Войти</Link>
        </span>
      </div>
    </AuthLayout>
  );
}
