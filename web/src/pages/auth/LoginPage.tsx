import { zodResolver } from '@hookform/resolvers/zod';
import { useEffect, useState } from 'react';
import { useForm } from 'react-hook-form';
import { Link, useLocation, useNavigate, useSearchParams } from 'react-router';
import type { z } from 'zod';
import { authApi } from '@/features/auth/authApi';
import { GOOGLE_NOTES, useGoogleEnabled } from '@/features/auth/google';
import { loginSchema, secondFactorSchema } from '@/features/auth/schemas';
import { applyServerErrors, describeError } from '@/features/auth/serverErrors';
import { signIn } from '@/features/auth/signIn';
import { ApiError } from '@/shared/api/problem';
import { useSession } from '@/shared/auth';
import { Button, FormAlert, TextField, useToast } from '@/shared/ui';
import { AuthLayout } from './AuthLayout';
import { GoogleButton } from './GoogleButton';

type Step = { kind: 'password' } | { kind: 'code'; challengeToken: string; email: string | null };

/** Вход: почта и пароль, или Google; при включённой 2FA — второй шаг с кодом. Переход после входа делает GuestOnly. */
export function LoginPage() {
  const location = useLocation();
  const navigate = useNavigate();
  // После Google сервер присылает токен второго шага в адресе: /login#challenge=…
  const [step, setStep] = useState<Step>(() => {
    const challengeToken = new URLSearchParams(location.hash.slice(1)).get('challenge');
    return challengeToken ? { kind: 'code', challengeToken, email: null } : { kind: 'password' };
  });
  useEffect(() => {
    // Прочитали — убираем из адресной строки и истории.
    if (location.hash) void navigate({ pathname: location.pathname, search: location.search }, { replace: true, state: location.state });
  }, [location, navigate]);
  const session = useSession();
  const notice =
    (location.state as { notice?: string } | null)?.notice ?? (session.status === 'anonymous' ? session.notice : undefined);

  return step.kind === 'password' ? (
    <PasswordStep notice={notice} onSecondFactor={(challengeToken, email) => setStep({ kind: 'code', challengeToken, email })} />
  ) : (
    <CodeStep challengeToken={step.challengeToken} email={step.email} onRestart={() => setStep({ kind: 'password' })} />
  );
}

type LoginForm = z.infer<typeof loginSchema>;

function PasswordStep({
  notice,
  onSecondFactor,
}: {
  notice: string | undefined;
  onSecondFactor: (challengeToken: string, email: string) => void;
}) {
  const [params] = useSearchParams();
  const google = useGoogleEnabled();
  const returned = GOOGLE_NOTES[params.get('google') ?? ''];
  const [formError, setFormError] = useState<{ text: string; unconfirmedEmail?: string } | null>(returned ? { text: returned } : null);
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<LoginForm>({ resolver: zodResolver(loginSchema), defaultValues: { email: '', password: '' } });

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    try {
      const result = await authApi.login(form);
      if (result.twoFactorRequired && result.challengeToken) {
        onSecondFactor(result.challengeToken, form.email);
      } else if (result.session) {
        signIn(result.session);
      }
    } catch (error) {
      if (error instanceof ApiError && error.code === 'auth.email_not_confirmed') {
        setFormError({ text: error.message, unconfirmedEmail: form.email });
        return;
      }
      const text = applyServerErrors(error, setError, ['email', 'password']);
      if (text) setFormError({ text: error instanceof ApiError && error.status === 429 ? describeError(error) : text });
    }
  });

  return (
    <AuthLayout title="Вход">
      {notice && !formError && <FormAlert tone="success">{notice}</FormAlert>}
      {formError && (
        <FormAlert>
          <span>{formError.text}</span>
          {formError.unconfirmedEmail && <ResendLink email={formError.unconfirmedEmail} />}
        </FormAlert>
      )}
      {google && (
        <>
          <GoogleButton prepare={() => Promise.resolve({ acceptMarketing: false, returnTo: params.get('returnTo') })} onError={(text) => setFormError(text ? { text } : null)} />
          <p className="auth__or">или по почте</p>
        </>
      )}
      <form className="auth__form" onSubmit={onSubmit} noValidate>
        <TextField label="Почта" type="email" autoComplete="username" inputMode="email" error={errors.email?.message} {...register('email')} />
        <TextField
          label="Пароль"
          type="password"
          autoComplete="current-password"
          error={errors.password?.message}
          {...register('password')}
        />
        <Button type="submit" fullWidth loading={isSubmitting} loadingLabel="Входим">
          Войти
        </Button>
      </form>
      <div className="auth__links">
        <Link to="/forgot-password">Забыли пароль?</Link>
        <Link to="/register">Создать аккаунт</Link>
      </div>
    </AuthLayout>
  );
}

function ResendLink({ email }: { email: string }) {
  const toast = useToast();
  const [state, setState] = useState<'idle' | 'sending' | 'sent'>('idle');

  const resend = async () => {
    setState('sending');
    try {
      await authApi.resendConfirmation(email);
      setState('sent');
      toast.show('Письмо отправлено. Проверьте почту, в том числе папку «Спам».', 'success');
    } catch (error) {
      setState('idle');
      toast.show(describeError(error), 'error');
    }
  };

  return (
    <button type="button" className="auth-link" onClick={resend} disabled={state !== 'idle'}>
      {state === 'sent' ? 'Письмо отправлено' : 'Отправить письмо ещё раз'}
    </button>
  );
}

type CodeForm = z.infer<typeof secondFactorSchema>;

function CodeStep({ challengeToken, email, onRestart }: { challengeToken: string; email: string | null; onRestart: () => void }) {
  const [formError, setFormError] = useState<string | null>(null);
  const [recovery, setRecovery] = useState(false);
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors, isSubmitting },
  } = useForm<CodeForm>({ resolver: zodResolver(secondFactorSchema), defaultValues: { code: '' } });

  const toggleRecovery = () => {
    reset({ code: '' });
    setFormError(null);
    setRecovery((value) => !value);
  };

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    try {
      const result = await authApi.loginSecondFactor({ challengeToken, code: form.code });
      if (result.session) signIn(result.session);
    } catch (error) {
      if (error instanceof ApiError && error.code === 'auth.challenge_invalid') {
        onRestart();
        return;
      }
      setFormError(applyServerErrors(error, setError, ['code']) ?? null);
      if (error instanceof ApiError && error.status === 429) setFormError(describeError(error));
    }
  });

  return (
    <AuthLayout
      title="Код подтверждения"
      lead={
        recovery
          ? 'Введите один из кодов восстановления, которые вы сохранили при подключении защиты. Каждый код работает один раз.'
          : `Для ${email ?? 'этого аккаунта'} включена защита кодом. Введите 6 цифр из приложения для кодов на телефоне.`
      }
    >
      {formError && <FormAlert>{formError}</FormAlert>}
      {!recovery && (
        <ol className="auth__steps">
          <li>Откройте на телефоне приложение, где при подключении сохранили ПромоБиржу: Google Authenticator, Microsoft Authenticator, 2FAS или «Пароли» на iPhone.</li>
          <li>Найдите строку «ПромоБиржа» — под ней 6 цифр. Они меняются каждые 30 секунд.</li>
          <li>Введите цифры, которые видите сейчас. Не успели — дождитесь новых.</li>
        </ol>
      )}
      <form className="auth__form" onSubmit={onSubmit} noValidate>
        <TextField
          key={recovery ? 'recovery' : 'totp'}
          className="code-input"
          label={recovery ? 'Код восстановления' : 'Код из приложения'}
          autoComplete="one-time-code"
          inputMode={recovery ? 'text' : 'numeric'}
          autoFocus
          error={errors.code?.message}
          {...register('code')}
        />
        <Button type="submit" fullWidth loading={isSubmitting} loadingLabel="Проверяем код">
          Подтвердить
        </Button>
      </form>
      <div className="auth__links">
        <button type="button" className="auth-link" onClick={toggleRecovery}>
          {recovery ? 'Ввести код из приложения' : 'Нет доступа к приложению'}
        </button>
        <button type="button" className="auth-link" onClick={onRestart}>
          Войти с другой почтой
        </button>
      </div>
    </AuthLayout>
  );
}
