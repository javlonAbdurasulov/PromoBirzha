import { useSession } from '@/shared/auth';
import { DataSection } from './DataSection';
import { EmailSection } from './EmailSection';
import { PasswordSection } from './PasswordSection';
import { SessionsSection } from './SessionsSection';
import { TwoFactorSection } from './TwoFactorSection';
import './account.css';

/** Безопасность аккаунта: устройства, пароль, вход с кодом, свои данные. */
export function SecurityPage() {
  const session = useSession();
  if (session.status !== 'authenticated') return null;

  return (
    <div className="page security">
      <div>
        <h1 className="page__title">Безопасность</h1>
        <p className="page__lead">За аккаунтом стоят деньги: проверьте, где выполнен вход, и включите код из приложения.</p>
      </div>
      <TwoFactorSection user={session.user} />
      <SessionsSection />
      <EmailSection email={session.user.email} />
      <PasswordSection />
      <DataSection user={session.user} />
    </div>
  );
}
