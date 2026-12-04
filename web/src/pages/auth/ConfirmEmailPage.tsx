import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router';
import { authApi } from '@/features/auth/authApi';
import { describeError } from '@/features/auth/serverErrors';
import { ApiError } from '@/shared/api/problem';
import { FormAlert, Spinner } from '@/shared/ui';
import { AuthLayout } from './AuthLayout';
import { ResendForm } from './ResendForm';
import { useTokenFromHash } from './tokenFromHash';

type State = { kind: 'checking' } | { kind: 'done' } | { kind: 'invalid' } | { kind: 'error'; text: string };

export function ConfirmEmailPage() {
  const token = useTokenFromHash();
  const [state, setState] = useState<State>(() => (token ? { kind: 'checking' } : { kind: 'invalid' }));
  const started = useRef(false);

  useEffect(() => {
    // Ссылка одноразовая: в StrictMode эффект запускается дважды, второй запрос получил бы «ссылка устарела».
    if (!token || started.current) return;
    started.current = true;
    authApi
      .confirmEmail(token)
      .then(() => setState({ kind: 'done' }))
      .catch((error: unknown) =>
        setState(
          error instanceof ApiError && error.code === 'auth.token_invalid'
            ? { kind: 'invalid' }
            : { kind: 'error', text: describeError(error) },
        ),
      );
  }, [token]);

  if (state.kind === 'checking') {
    return (
      <AuthLayout title="Подтверждаем почту">
        <Spinner size={28} label="Подтверждаем почту" />
      </AuthLayout>
    );
  }

  if (state.kind === 'done') {
    return (
      <AuthLayout title="Почта подтверждена" lead="Теперь можно войти и заполнить профиль.">
        <Link to="/login" className="btn btn--primary btn--full">
          <span className="btn__label">Войти</span>
        </Link>
      </AuthLayout>
    );
  }

  return (
    <AuthLayout title="Ссылка не сработала">
      <FormAlert>
        {state.kind === 'error'
          ? state.text
          : 'Ссылка устарела или уже использована. Если вы уже подтвердили почту — просто войдите. Если нет — запросите новое письмо.'}
      </FormAlert>
      <ResendForm kind="confirmation" />
      <div className="auth__links">
        <Link to="/login">Перейти ко входу</Link>
      </div>
    </AuthLayout>
  );
}
