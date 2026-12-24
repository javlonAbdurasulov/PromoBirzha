import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect } from 'react';
import { Link, NavLink, Outlet } from 'react-router';
import { bindNotificationLive } from '@/features/notifications/notificationLive';
import { bindOrderLive } from '@/features/orders/orderLive';
import { needsAttention, nextStep } from '@/features/orders/orderNext';
import { sideOf } from '@/features/orders/orderText';
import { orderKeys, ordersApi } from '@/features/orders/ordersApi';
import { toNumber } from '@/shared/api/required';
import type { AccountRole } from '@/shared/api/types';
import { connectOrderHub, disconnectOrderHub } from '@/shared/realtime/orderHub';
import { useSession } from '@/shared/auth';
import { useNow } from '@/shared/lib/useNow';
import { useScrollToTop } from '@/shared/lib/useScrollToTop';
import { AccountChip } from './AccountChip';
import { NotificationBell } from './NotificationBell';
import { OfflineBanner } from './OfflineBanner';
import './app.css';

/** Шапка и контент всех страниц, кроме витрины на главной. */
export function AppShell() {
  useScrollToTop();
  return (
    <>
      <LiveUpdates />
      <OfflineBanner />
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
  const party = user.role === 'blogger' || user.role === 'company';

  // Каждый день: каталог, задания, заказы, баланс, уведомления. Профиль, настройки и выход — в кабинете (кнопка с именем).
  return (
    <nav className="appbar__nav" aria-label="Аккаунт">
      <NavLink to="/catalog" className="appbar__link">
        Блогеры
      </NavLink>
      {party && (
        <>
          <NavLink to="/tasks" className="appbar__link">
            Задания
          </NavLink>
          <NavLink to="/orders" className="appbar__link">
            Заказы
            <OrderCounters role={user.role} />
          </NavLink>
          <NavLink to="/wallet" className="appbar__link">
            Баланс
          </NavLink>
        </>
      )}
      {!party && (
        <NavLink to="/admin" className="appbar__link">
          Модерация
        </NavLink>
      )}
      {party && <NotificationBell />}
      <AccountChip user={user} />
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

/**
 * Рядом со ссылкой «Заказы»: сколько заказов ждут вашего действия (ответить, оплатить, выложить или проверить пост,
 * новые сообщения) и, отдельным жёлтым значком, сколько непрочитанных сообщений. Заказы, где ждём другую сторону,
 * не считаются — число в шапке означает «есть что сделать».
 */
function OrderCounters({ role }: { role: AccountRole }) {
  const orders = useQuery({ queryKey: orderKeys.list, queryFn: ordersApi.list, staleTime: 30_000 });
  const now = useNow();
  const list = orders.data ?? [];
  const active = list.filter((order) => needsAttention(order, nextStep(order, sideOf(order, role), now))).length;
  const unread = list.reduce((sum, order) => sum + (toNumber(order.unreadMessages) ?? 0), 0);
  return (
    <>
      {active > 0 && (
        <span className="appbar__count appbar__count--hot" title="Ждут вашего действия">
          <span className="visually-hidden">, ждут вашего действия: </span>
          {active}
        </span>
      )}
      {unread > 0 && (
        <span className="appbar__badge" title="Непрочитанные сообщения">
          <span className="visually-hidden">, непрочитанных сообщений: </span>
          {unread}
        </span>
      )}
    </>
  );
}
