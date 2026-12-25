import { useMutation } from '@tanstack/react-query';
import { authApi } from '@/features/auth/authApi';
import { describeError } from '@/features/auth/serverErrors';
import { Button, Card, FormAlert } from '@/shared/ui';

/** Аккаунт создан через Google, пароля нет (ADR 0042). Задать его можно по ссылке из письма — как при сбросе. */
export function SetPasswordSection({ email }: { email: string }) {
  const send = useMutation({ mutationFn: () => authApi.forgotPassword(email) });

  return (
    <Card className="security__section" aria-labelledby="set-password-title">
      <div>
        <h2 id="set-password-title">Пароль</h2>
        <p className="security__text">
          Вы входите через Google с почтой <strong>{email}</strong>, пароля у аккаунта нет. Он понадобится, чтобы сменить почту, включить вход с кодом
          из приложения или удалить аккаунт. Вход через Google останется.
        </p>
      </div>
      {send.isSuccess ? (
        <FormAlert tone="success">Письмо отправлено на {email}. Ссылка действует 30 минут. После смены пароля войдите заново.</FormAlert>
      ) : (
        <>
          {send.isError && <FormAlert>{describeError(send.error)}</FormAlert>}
          <div>
            <Button loading={send.isPending} loadingLabel="Отправляем" onClick={() => send.mutate()}>
              Задать пароль
            </Button>
          </div>
        </>
      )}
    </Card>
  );
}
