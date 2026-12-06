import { useQuery } from '@tanstack/react-query';
import { ShieldAlert } from 'lucide-react';
import { Link } from 'react-router';
import { authApi } from '@/features/auth/authApi';
import { AuditJournal } from '@/pages/admin/AuditJournal';
import { ModerationQueue } from '@/pages/admin/ModerationQueue';
import { PayoutsQueue } from '@/pages/admin/PayoutsQueue';
import { ReconciliationPanel } from '@/pages/admin/ReconciliationPanel';
import { StatsReviewQueue } from '@/pages/admin/StatsReviewQueue';
import { DisputesQueue } from '@/pages/admin/DisputesQueue';
import { ApiError } from '@/shared/api/problem';
import { useSession } from '@/shared/auth';
import { EmptyState, ErrorState, Skeleton } from '@/shared/ui';

/** Админка открывается только после входа с кодом: сервер проверяет это сам, страница объясняет. */
export function AdminHomePage() {
  const access = useQuery({ queryKey: ['admin', 'access'], queryFn: authApi.adminAccessCheck, retry: false });
  const session = useSession();
  const isAdmin = session.status === 'authenticated' && session.user.role === 'admin';

  return (
    <div className="page">
      <h1 className="page__title">Модерация</h1>
      {access.isPending && <Skeleton height={120} />}
      {access.isSuccess && <ModerationQueue />}
      {access.isSuccess && <StatsReviewQueue />}
      {access.isSuccess && <DisputesQueue />}
      {access.isSuccess && <PayoutsQueue />}
      {access.isSuccess && <ReconciliationPanel canRun={isAdmin} />}
      {access.isSuccess && isAdmin && <AuditJournal />}
      {access.isError &&
        (access.error instanceof ApiError && access.error.status === 403 ? (
          <EmptyState
            icon={<ShieldAlert size={22} strokeWidth={1.75} />}
            title="Нужен вход с кодом из приложения"
            description="Администраторы попадают в админку только со вторым фактором. Включите его, затем выйдите и войдите снова."
            action={
              <Link className="btn btn--primary" to="/account/security">
                <span className="btn__label">Настроить вход с кодом</span>
              </Link>
            }
          />
        ) : (
          <ErrorState
            error={access.error instanceof ApiError ? access.error : new ApiError('unexpected', 'Не удалось проверить доступ.')}
            onRetry={() => void access.refetch()}
          />
        ))}
    </div>
  );
}
