import { ShieldAlert } from 'lucide-react';
import { Link } from 'react-router';
import { useSession } from '@/shared/auth';
import { EmptyState } from '@/shared/ui';

/** Напоминание включить вход с кодом: показывается в кабинетах, пока второй фактор выключен. */
export function TwoFactorNudge() {
  const session = useSession();
  if (session.status !== 'authenticated' || session.user.twoFactorEnabled) return null;

  return (
    <EmptyState
      icon={<ShieldAlert size={22} strokeWidth={1.75} />}
      title="Включите вход с кодом"
      description="Через аккаунт проходят деньги. Код из приложения защитит его, даже если пароль утечёт."
      action={
        <Link className="btn btn--primary" to="/account/security">
          <span className="btn__label">Перейти к безопасности</span>
        </Link>
      }
    />
  );
}
