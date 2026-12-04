import { zodResolver } from '@hookform/resolvers/zod';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import type { z } from 'zod';
import { authApi } from '@/features/auth/authApi';
import { emailOnlySchema } from '@/features/auth/schemas';
import { applyServerErrors } from '@/features/auth/serverErrors';
import { Button, FormAlert, TextField } from '@/shared/ui';

type EmailForm = z.infer<typeof emailOnlySchema>;

const TEXT = {
  confirmation: {
    button: 'Отправить письмо',
    done: 'Если почта зарегистрирована и ещё не подтверждена, новое письмо уже в пути.',
  },
  reset: {
    button: 'Отправить ссылку',
    done: 'Если почта зарегистрирована, письмо со ссылкой уже в пути. Ссылка действует 30 минут.',
  },
} as const;

/** Запрос письма по почте. Ответ одинаковый, есть такой аккаунт или нет, — и текст тоже. */
export function ResendForm({ kind }: { kind: 'confirmation' | 'reset' }) {
  const [sent, setSent] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<EmailForm>({ resolver: zodResolver(emailOnlySchema), defaultValues: { email: '' } });

  const onSubmit = handleSubmit(async ({ email }) => {
    setFormError(null);
    try {
      await (kind === 'reset' ? authApi.forgotPassword(email) : authApi.resendConfirmation(email));
      setSent(true);
    } catch (error) {
      setFormError(applyServerErrors(error, setError, ['email']));
    }
  });

  if (sent) {
    return <FormAlert tone="success">{TEXT[kind].done}</FormAlert>;
  }

  return (
    <form className="auth__form" onSubmit={onSubmit} noValidate>
      {formError && <FormAlert>{formError}</FormAlert>}
      <TextField label="Почта" type="email" autoComplete="email" inputMode="email" error={errors.email?.message} {...register('email')} />
      <Button type="submit" fullWidth loading={isSubmitting} loadingLabel="Отправляем">
        {TEXT[kind].button}
      </Button>
    </form>
  );
}
