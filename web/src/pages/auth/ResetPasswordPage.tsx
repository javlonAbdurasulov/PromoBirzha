import { zodResolver } from '@hookform/resolvers/zod';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { Link, useNavigate } from 'react-router';
import type { z } from 'zod';
import { authApi } from '@/features/auth/authApi';
import { PASSWORD_MIN, resetPasswordSchema } from '@/features/auth/schemas';
import { applyServerErrors } from '@/features/auth/serverErrors';
import { ApiError } from '@/shared/api/problem';
import { Button, FormAlert, TextField } from '@/shared/ui';
import { AuthLayout } from './AuthLayout';
import { useTokenFromHash } from './tokenFromHash';

type ResetForm = z.infer<typeof resetPasswordSchema>;

export function ResetPasswordPage() {
  const navigate = useNavigate();
  const token = useTokenFromHash();
  const [expired, setExpired] = useState(token === null);
  const [formError, setFormError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    setError,
    formState: { errors, isSubmitting },
  } = useForm<ResetForm>({ resolver: zodResolver(resetPasswordSchema), defaultValues: { newPassword: '', repeatPassword: '' } });

  const onSubmit = handleSubmit(async ({ newPassword }) => {
    if (!token) return;
    setFormError(null);
    try {
      await authApi.resetPassword({ token, newPassword });
      await navigate('/login', {
        replace: true,
        state: { notice: 'Пароль изменён, все устройства отключены. Войдите с новым паролем.' },
      });
    } catch (error) {
      if (error instanceof ApiError && error.code === 'auth.token_invalid') {
        setExpired(true);
        return;
      }
      setFormError(applyServerErrors(error, setError, ['newPassword']));
    }
  });

  if (expired) {
    return (
      <AuthLayout title="Ссылка устарела">
        <FormAlert>Ссылка для смены пароля действует 30 минут и срабатывает один раз. Запросите новую.</FormAlert>
        <Link to="/forgot-password" className="btn btn--primary btn--full">
          <span className="btn__label">Запросить новую ссылку</span>
        </Link>
      </AuthLayout>
    );
  }

  return (
    <AuthLayout title="Новый пароль" lead="После смены пароля мы выйдем со всех устройств.">
      {formError && <FormAlert>{formError}</FormAlert>}
      <form className="auth__form" onSubmit={onSubmit} noValidate>
        <TextField
          label="Новый пароль"
          type="password"
          autoComplete="new-password"
          hint={`Не короче ${PASSWORD_MIN} символов.`}
          error={errors.newPassword?.message}
          {...register('newPassword')}
        />
        <TextField
          label="Повторите пароль"
          type="password"
          autoComplete="new-password"
          error={errors.repeatPassword?.message}
          {...register('repeatPassword')}
        />
        <Button type="submit" fullWidth loading={isSubmitting} loadingLabel="Сохраняем">
          Сохранить пароль
        </Button>
      </form>
    </AuthLayout>
  );
}
