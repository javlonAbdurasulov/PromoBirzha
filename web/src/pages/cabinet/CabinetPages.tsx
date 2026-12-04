import { useQuery } from '@tanstack/react-query';
import { ShieldAlert, ShieldCheck } from 'lucide-react';
import { Link } from 'react-router';
import { authApi } from '@/features/auth/authApi';
import { ApiError } from '@/shared/api/problem';
import { useSession } from '@/shared/auth';
import { EmptyState, ErrorState, Skeleton } from '@/shared/ui';

/** Кабинеты ролей. Наполнение — с фазы 1б (профиль блогера, календарь); пока — честная заглушка. */
function CabinetIntro({ title, text }: { title: string; text: string }) {
  const session = useSession();
  const twoFactorOff = session.status === 'authenticated' && !session.user.twoFactorEnabled;

  return (
    <div className="page">
      <div>
        <h1 className="page__title">{title}</h1>
        <p className="page__lead">{text}</p>
      </div>
      {twoFactorOff && (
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
      )}
    </div>
  );
}

export function BloggerHomePage() {
  return <CabinetIntro title="Кабинет блогера" text="Скоро здесь появятся профиль, цены за форматы и календарь свободных дат." />;
}

export function CompanyHomePage() {
  return <CabinetIntro title="Кабинет компании" text="Скоро здесь появятся каталог блогеров и ваши заказы." />;
}

/** Админка открывается только после входа с кодом: сервер проверяет это сам, страница объясняет. */
export function AdminHomePage() {
  const access = useQuery({ queryKey: ['admin', 'access'], queryFn: authApi.adminAccessCheck, retry: false });

  return (
    <div className="page">
      <h1 className="page__title">Администрирование</h1>
      {access.isPending && <Skeleton height={120} />}
      {access.isSuccess && (
        <EmptyState
          icon={<ShieldCheck size={22} strokeWidth={1.75} />}
          title="Доступ открыт"
          description="Вы вошли с кодом из приложения. Разделы модерации появятся в следующих фазах."
        />
      )}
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
