import { LogOut, ShieldCheck } from 'lucide-react';
import { useState } from 'react';
import { Link, NavLink, Outlet, useNavigate } from 'react-router';
import { homeFor, ROLE_TITLE } from '@/features/auth/homeFor';
import { logout, useSession } from '@/shared/auth';
import { Button } from '@/shared/ui';
import './app.css';

/** Шапка и контент всех страниц, кроме витрины на главной. */
export function AppShell() {
  return (
    <>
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
