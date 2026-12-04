import { zodResolver } from '@hookform/resolvers/zod';
import { useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import type { z } from 'zod';
import { authApi } from '@/features/auth/authApi';
import { changePasswordSchema, PASSWORD_MIN } from '@/features/auth/schemas';
import { applyServerErrors } from '@/features/auth/serverErrors';
import { Button, Card, FormAlert, TextField, useToast } from '@/shared/ui';

type PasswordForm = z.infer<typeof changePasswordSchema>;

export function PasswordSection() {
  const toast = useToast();
  const queryClient = useQueryClient();
  const [formError, setFormError] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors, isSubmitting },
  } = useForm<PasswordForm>({
    resolver: zodResolver(changePasswordSchema),
    defaultValues: { currentPassword: '', newPassword: '' },
  });

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    try {
      await authApi.changePassword(form);
      reset();
      toast.show('Пароль изменён. Остальные устройства отключены.', 'success');
      void queryClient.invalidateQueries({ queryKey: ['auth', 'sessions'] });
    } catch (error) {
      setFormError(applyServerErrors(error, setError, ['currentPassword', 'newPassword']));
    }
  });

  return (
    <Card className="security__section" aria-labelledby="password-title">
      <div>
        <h2 id="password-title">Смена пароля</h2>
        <p className="security__text">После смены пароля это устройство останется в системе, остальные выйдут.</p>
      </div>
      {formError && <FormAlert>{formError}</FormAlert>}
      <form className="security__form" onSubmit={onSubmit} noValidate>
        <TextField
          label="Текущий пароль"
          type="password"
          autoComplete="current-password"
          error={errors.currentPassword?.message}
          {...register('currentPassword')}
        />
        <TextField
          label="Новый пароль"
          type="password"
          autoComplete="new-password"
          hint={`Не короче ${PASSWORD_MIN} символов.`}
          error={errors.newPassword?.message}
          {...register('newPassword')}
        />
        <Button type="submit" variant="secondary" loading={isSubmitting} loadingLabel="Сохраняем">
          Сменить пароль
        </Button>
      </form>
    </Card>
  );
}
