import { useSession } from '@/shared/auth';
import { EmailSection } from './EmailSection';
import { PasswordSection } from './PasswordSection';
import { SetPasswordSection } from './SetPasswordSection';
import { SessionsSection } from './SessionsSection';
import { TwoFactorSection } from './TwoFactorSection';
import './account.css';

/** Безопасность аккаунта: устройства, почта, пароль, вход с кодом. */
export function SecurityPage() {
  const session = useSession();
  if (session.status !== 'authenticated') return null;

  return (
    <div className="page security">
      <div>
        <h1 className="page__title">Безопасность</h1>
        <p className="page__lead">За аккаунтом стоят деньги: проверьте, где выполнен вход, и включите код из приложения.</p>
      </div>
      {session.user.hasPassword === false ? (
        <>
          <SetPasswordSection email={session.user.email} />
          <SessionsSection />
        </>
      ) : (
        <>
          <TwoFactorSection user={session.user} />
          <SessionsSection />
          <EmailSection email={session.user.email} />
          <PasswordSection />
        </>
      )}
    </div>
  );
}
