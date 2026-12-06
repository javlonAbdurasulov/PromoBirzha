import { useQuery, useQueryClient } from '@tanstack/react-query';
import { LogOut, ShieldCheck } from 'lucide-react';
import { useEffect, useState } from 'react';
import { Link, NavLink, Outlet, useNavigate } from 'react-router';
import { homeFor, ROLE_TITLE } from '@/features/auth/homeFor';
import { bindNotificationLive } from '@/features/notifications/notificationLive';
import { bindOrderLive } from '@/features/orders/orderLive';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { toNumber } from '@/shared/api/required';
import { connectOrderHub, disconnectOrderHub } from '@/shared/realtime/orderHub';
import { logout, useSession } from '@/shared/auth';
import { Button } from '@/shared/ui';
import { NotificationBell } from './NotificationBell';
import './app.css';

/** Шапка и контент всех страниц, кроме витрины на главной. */
export function AppShell() {
  return (
    <>
      <LiveUpdates />
      <a className="skip-link" href="#content">
        К содержимому
      </a>
      <header className="appbar">
        <div className="appbar__inner">
          <Link to="/" className="brand">
            ПромоБиржа
          </Link>
          <AccountMenu />
        </div>
      </header>
      <main id="content" className="app-main">
        <Outlet />
      </main>
      <footer className="app-footer">
        <nav aria-label="Документы">
          <Link to="/legal/terms">Пользовательское соглашение</Link>
          <Link to="/legal/privacy">Персональные данные</Link>
        </nav>
      </footer>
    </>
  );
}

export function AccountMenu() {
  const session = useSession();
  const navigate = useNavigate();
  const [leaving, setLeaving] = useState(false);

  if (session.status === 'loading') return null;

  if (session.status === 'anonymous') {
    return (
      <nav className="appbar__nav" aria-label="Вход">
        <NavLink to="/catalog" className="appbar__link">
          Блогеры
        </NavLink>
        <NavLink to="/login" className="appbar__link">
          Войти
        </NavLink>
        <Link to="/register" className="btn btn--secondary appbar__cta">
          <span className="btn__label">Регистрация</span>
        </Link>
      </nav>
    );
  }

  const { user } = session;
  const signOut = async () => {
    setLeaving(true);
    // Сначала уходим на публичную страницу, чтобы защищённая не успела запросить вход с возвратом.
    void navigate('/', { replace: true });
    await logout();
  };

  return (
    <nav className="appbar__nav" aria-label="Аккаунт">
      <NavLink to="/catalog" className="appbar__link">
        Блогеры
      </NavLink>
      <NavLink to={homeFor(user.role)} className="appbar__link">
        Кабинет
      </NavLink>
      {(user.role === 'blogger' || user.role === 'company') && (
        <>
          <NavLink to="/orders" className="appbar__link">
            Заказы
            <UnreadTotal />
          </NavLink>
          <NavLink to="/wallet" className="appbar__link">
            Баланс
          </NavLink>
        </>
      )}
      <NavLink to="/account/security" className="appbar__link">
        <ShieldCheck size={16} strokeWidth={1.75} aria-hidden="true" />
        Безопасность
      </NavLink>
      {(user.role === 'blogger' || user.role === 'company') && <NotificationBell />}
      <span className="appbar__who" title={user.email}>
        <span className="appbar__email">{user.email}</span>
        <span className="appbar__role">{ROLE_TITLE[user.role]}</span>
      </span>
      <Button variant="ghost" onClick={signOut} loading={leaving} loadingLabel="Выходим" icon={<LogOut size={16} strokeWidth={1.75} />}>
        Выйти
      </Button>
    </nav>
  );
}

export function NotFoundPage() {
  return (
    <div className="page page--narrow">
      <h1 className="page__title">Такой страницы нет</h1>
      <p className="page__lead">Проверьте адрес или вернитесь на главную.</p>
      <Link className="btn btn--secondary" to="/">
        <span className="btn__label">На главную</span>
      </Link>
    </div>
  );
}

/** Живые обновления заказов и уведомлений: соединение с хабом, пока человек вошёл; события — в кэш запросов. */
function LiveUpdates() {
  const queryClient = useQueryClient();
  const session = useSession();
  const signedIn = session.status === 'authenticated';

  useEffect(() => bindOrderLive(queryClient), [queryClient]);
  useEffect(() => bindNotificationLive(queryClient), [queryClient]);
  useEffect(() => {
    if (!signedIn) return;
    connectOrderHub();
    return disconnectOrderHub;
  }, [signedIn]);

  return null;
}

/** Сколько непрочитанных сообщений во всех заказах — рядом со ссылкой «Заказы». */
function UnreadTotal() {
  const orders = useQuery({ queryKey: orderKeys.list, queryFn: ordersApi.list, staleTime: 30_000 });
  const total = (orders.data ?? []).reduce((sum, order) => sum + (toNumber(order.unreadMessages) ?? 0), 0);
  if (total === 0) return null;
  return (
    <span className="appbar__badge">
      <span className="visually-hidden">, непрочитанных сообщений: </span>
      {total}
    </span>
  );
}
