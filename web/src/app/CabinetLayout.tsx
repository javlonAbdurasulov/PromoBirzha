import { LogOut } from 'lucide-react';
import { NavLink, Outlet } from 'react-router';
import { useSession } from '@/shared/auth';
import { UnsavedChangesGuard } from '@/shared/ui';
import { sectionsFor, useSignOut, type Section } from './cabinetSections';

/**
 * Кабинет: слева разделы (профиль — настройки аккаунта — выход), справа выбранный раздел.
 * На узком экране разделы становятся лентой вкладок над содержимым.
 */
export function CabinetLayout() {
  const session = useSession();
  const { leaving, signOut } = useSignOut();
  if (session.status !== 'authenticated') return null;

  const { user } = session;
  const { own, account } = sectionsFor(user.role);

  return (
    <div className="cabinet-layout">
      <nav className="cabinet-nav" aria-label="Разделы кабинета">
        <ul className="cabinet-nav__list">
          {own.map((section) => (
            <SectionLink key={section.to} section={section} />
          ))}
        </ul>
        <ul className="cabinet-nav__list cabinet-nav__list--account">
          {account.map((section) => (
            <SectionLink key={section.to} section={section} />
          ))}
        </ul>
        <div className="cabinet-nav__foot">
          <span className="cabinet-nav__email" title={user.email}>
            {user.email}
          </span>
          <button type="button" className="cabinet-nav__link cabinet-nav__logout" onClick={() => void signOut()} disabled={leaving}>
            <LogOut size={18} strokeWidth={1.75} aria-hidden="true" />
            {leaving ? 'Выходим…' : 'Выйти'}
          </button>
        </div>
      </nav>
      <div className="cabinet-layout__content">
        <Outlet />
      </div>
      <UnsavedChangesGuard />
    </div>
  );
}

function SectionLink({ section }: { section: Section }) {
  const Icon = section.icon;
  return (
    <li>
      <NavLink to={section.to} end={section.end ?? false} className="cabinet-nav__link">
        <Icon size={18} strokeWidth={1.75} aria-hidden="true" />
        {section.label}
      </NavLink>
    </li>
  );
}
