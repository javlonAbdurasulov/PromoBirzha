import { zodResolver } from '@hookform/resolvers/zod';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import type { z } from 'zod';
import { authApi } from '@/features/auth/authApi';
import { changeEmailSchema } from '@/features/auth/schemas';
import { applyServerErrors } from '@/features/auth/serverErrors';
import { Button, Card, FormAlert, TextField } from '@/shared/ui';

type EmailForm = z.infer<typeof changeEmailSchema>;

/** Смена почты: письмо уходит на новый адрес, почта меняется только после перехода по ссылке. */
export function EmailSection({ email }: { email: string }) {
  const [formError, setFormError] = useState<string | null>(null);
  const [sentTo, setSentTo] = useState<string | null>(null);
  const {
    register,
    handleSubmit,
    setError,
    reset,
    formState: { errors, isSubmitting },
  } = useForm<EmailForm>({
    resolver: zodResolver(changeEmailSchema),
    defaultValues: { newEmail: '', password: '' },
  });

  const onSubmit = handleSubmit(async (form) => {
    setFormError(null);
    try {
      await authApi.changeEmail(form);
      setSentTo(form.newEmail);
      reset();
    } catch (error) {
      setFormError(applyServerErrors(error, setError, ['newEmail', 'password']));
    }
  });

  return (
    <Card className="security__section" aria-labelledby="email-title">
      <div>
        <h2 id="email-title">Почта</h2>
        <p className="security__text">
          Сейчас: <strong>{email}</strong>. На новую почту придёт ссылка — почта сменится, когда вы по ней перейдёте. После этого
          нужно будет войти заново на всех устройствах.
        </p>
      </div>
      {sentTo && (
        <FormAlert tone="success">
          Письмо отправлено на {sentTo}. Ссылка действует 2 часа. Пока вы по ней не перешли, вход — по старой почте.
        </FormAlert>
      )}
      {formError && <FormAlert>{formError}</FormAlert>}
      <form className="security__form" onSubmit={onSubmit} noValidate>
        <TextField label="Новая почта" type="email" autoComplete="email" error={errors.newEmail?.message} {...register('newEmail')} />
        <TextField
          label="Пароль от аккаунта"
          type="password"
          autoComplete="current-password"
          hint="Чтобы никто не сменил почту с чужого устройства"
          error={errors.password?.message}
          {...register('password')}
        />
        <Button type="submit" variant="secondary" loading={isSubmitting} loadingLabel="Отправляем">
          Сменить почту
        </Button>
      </form>
    </Card>
  );
}
