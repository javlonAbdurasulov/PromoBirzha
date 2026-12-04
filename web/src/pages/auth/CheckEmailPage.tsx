import { useEffect, useState } from 'react';
import { Link, useLocation } from 'react-router';
import { authApi } from '@/features/auth/authApi';
import { describeError } from '@/features/auth/serverErrors';
import { Button, FormAlert } from '@/shared/ui';
import { AuthLayout } from './AuthLayout';

const RESEND_COOLDOWN_SECONDS = 60;

/** После регистрации: куда ушло письмо и как отправить его ещё раз. Почта — из состояния перехода, не из адреса страницы. */
export function CheckEmailPage() {
  const location = useLocation();
  const email = (location.state as { email?: string } | null)?.email;
  const [readyAt, setReadyAt] = useState(() => Date.now() + RESEND_COOLDOWN_SECONDS * 1000);
  const [now, setNow] = useState(() => Date.now());
  const [message, setMessage] = useState<{ tone: 'success' | 'error'; text: string } | null>(null);
  const [sending, setSending] = useState(false);

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, []);

  const secondsLeft = Math.max(0, Math.ceil((readyAt - now) / 1000));

  const resend = async () => {
    if (!email) return;
    setSending(true);
    setMessage(null);
    try {
      await authApi.resendConfirmation(email);
      setMessage({ tone: 'success', text: 'Отправили новое письмо. Ссылка из прошлого письма больше не работает.' });
      setReadyAt(Date.now() + RESEND_COOLDOWN_SECONDS * 1000);
    } catch (error) {
      setMessage({ tone: 'error', text: describeError(error) });
    } finally {
      setSending(false);
    }
  };

  return (
    <AuthLayout
      title="Проверьте почту"
      lead={
        email ? (
          <>
            Мы отправили ссылку для подтверждения на <strong>{email}</strong>. Она действует сутки.
          </>
        ) : (
          'Мы отправили ссылку для подтверждения на почту, которую вы указали. Она действует сутки.'
        )
      }
    >
      {message && <FormAlert tone={message.tone}>{message.text}</FormAlert>}
      <p className="auth__lead">Письма нет несколько минут? Загляните в «Спам» или отправьте ещё раз.</p>
      {email && (
        <Button variant="secondary" fullWidth onClick={resend} loading={sending} loadingLabel="Отправляем" disabled={secondsLeft > 0}>
          {secondsLeft > 0 ? `Отправить ещё раз через ${secondsLeft} с` : 'Отправить письмо ещё раз'}
        </Button>
      )}
      <div className="auth__links">
        <Link to="/login">Перейти ко входу</Link>
        <Link to="/register">Указать другую почту</Link>
      </div>
    </AuthLayout>
  );
}
