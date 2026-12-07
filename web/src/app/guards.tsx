import { ShieldX } from 'lucide-react';
import { Link, Navigate, Outlet, useLocation, useSearchParams } from 'react-router';
import { homeFor } from '@/features/auth/homeFor';
import type { AccountRole } from '@/shared/api/types';
import { loginPath, safeReturnTo, useSession } from '@/shared/auth';
import { EmptyState, Spinner } from '@/shared/ui';
import { LegalGate } from './LegalGate';

/** Пока восстанавливаем вход по cookie — спокойный индикатор, а не мигающая форма входа. */
export function PageLoader() {
  return (
    <div className="page-loader">
      <Spinner size={28} label="Проверяем вход" />
    </div>
  );
}

/** Только для вошедших. Остальных — на вход с возвратом сюда же. Новая редакция документов — сначала согласие. */
export function RequireAuth() {
  const session = useSession();
  const location = useLocation();

  if (session.status === 'loading') return <PageLoader />;
  if (session.status === 'anonymous') {
    return <Navigate to={loginPath(`${location.pathname}${location.search}`)} replace />;
  }
  return (
    <LegalGate>
      <Outlet />
    </LegalGate>
  );
}

/** Только для указанных ролей. Чужая роль видит объяснение, а не пустой экран. */
export function RequireRole({ roles }: { roles: readonly AccountRole[] }) {
  const session = useSession();
  if (session.status !== 'authenticated') return <PageLoader />;

  if (!roles.includes(session.user.role)) {
    return (
      <div className="page">
        <EmptyState
          icon={<ShieldX size={22} strokeWidth={1.75} />}
          title="Этот раздел для другой роли"
          description="Ваш кабинет открывается по ссылке ниже."
          action={
            <Link className="btn btn--secondary" to={homeFor(session.user.role)}>
              <span className="btn__label">Перейти в свой кабинет</span>
            </Link>
          }
        />
      </div>
    );
  }
  return <Outlet />;
}

/**
 * Вход и регистрация — только для гостей. Вошедшего отправляем туда, откуда его прислали
 * (если это внутренний путь), иначе в кабинет его роли.
 */
export function GuestOnly() {
  const session = useSession();
  const [params] = useSearchParams();

  if (session.status === 'loading') return <PageLoader />;
  if (session.status === 'authenticated') {
    return <Navigate to={safeReturnTo(params.get('returnTo'), homeFor(session.user.role))} replace />;
  }
  return <Outlet />;
}
