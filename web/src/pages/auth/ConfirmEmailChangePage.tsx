import { useEffect, useRef, useState } from 'react';
import { Link } from 'react-router';
import { authApi } from '@/features/auth/authApi';
import { describeError } from '@/features/auth/serverErrors';
import { ApiError } from '@/shared/api/problem';
import { signedOutEverywhere } from '@/shared/auth';
import { FormAlert, Spinner } from '@/shared/ui';
import { AuthLayout } from './AuthLayout';
import { useTokenFromHash } from './tokenFromHash';

type State = { kind: 'checking' } | { kind: 'done' } | { kind: 'invalid' } | { kind: 'error'; text: string };

const DONE_NOTICE = 'Почта изменена. Войдите с новой почтой.';

/** Подтверждение новой почты по ссылке из письма. Сервер после смены закрывает все сессии. */
export function ConfirmEmailChangePage() {
  const token = useTokenFromHash();
  const [state, setState] = useState<State>(() => (token ? { kind: 'checking' } : { kind: 'invalid' }));
  const started = useRef(false);

  useEffect(() => {
    if (!token || started.current) return;
    started.current = true;
    authApi
      .confirmEmailChange(token)
      .then(() => {
        // Сессии отозваны на сервере — здесь и в соседних вкладках забываем старый вход.
        signedOutEverywhere(DONE_NOTICE);
        setState({ kind: 'done' });
      })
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
      <AuthLayout title="Меняем почту">
        <Spinner size={28} label="Меняем почту" />
      </AuthLayout>
    );
  }

  if (state.kind === 'done') {
    return (
      <AuthLayout title="Почта изменена" lead="Мы вышли из аккаунта на всех устройствах. Войдите с новой почтой.">
        <Link to="/login" state={{ notice: DONE_NOTICE }} className="btn btn--primary btn--full">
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
          : 'Ссылка устарела или уже использована. Почта осталась прежней — запросите смену ещё раз в настройках безопасности.'}
      </FormAlert>
      <div className="auth__links">
        <Link to="/account/security">К настройкам безопасности</Link>
      </div>
    </AuthLayout>
  );
}
