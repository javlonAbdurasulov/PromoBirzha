import { useQuery } from '@tanstack/react-query';
import { ChevronDown, LogOut } from 'lucide-react';
import { useEffect, useId, useRef, useState } from 'react';
import { Link } from 'react-router';
import { ROLE_TITLE } from '@/features/auth/homeFor';
import { mainChannelOf } from '@/features/profile/mainChannel';
import { profileApi, profileKeys } from '@/features/profile/profileApi';
import type { Me } from '@/shared/api/types';
import { initials } from '@/shared/lib/format';
import { sectionsFor, useSignOut, type Section } from './cabinetSections';

interface Identity {
  name: string;
  imageUrl: string | null;
}

/** Кто вошёл — по-человечески: компания — названием и логотипом, блогер — основным аккаунтом и фото. */
function useIdentity(user: Me): Identity {
  const blogger = useQuery({
    queryKey: profileKeys.blogger,
    queryFn: profileApi.ownBlogger,
    enabled: user.role === 'blogger',
    staleTime: 60_000,
  });
  const company = useQuery({
    queryKey: profileKeys.company,
    queryFn: profileApi.ownCompany,
    enabled: user.role === 'company',
    staleTime: 60_000,
  });

  if (user.role === 'blogger' && blogger.data) {
    const main = mainChannelOf(blogger.data);
    return { name: main ? `@${main.handle}` : blogger.data.displayName, imageUrl: blogger.data.avatarUrl ?? null };
  }
  if (user.role === 'company' && company.data) {
    return { name: company.data.name, imageUrl: company.data.logoUrl ?? null };
  }
  // Профиль ещё не заполнен или это сотрудник — по роли; почта — в кабинете.
  return { name: ROLE_TITLE[user.role], imageUrl: null };
}

/**
 * Аватар и имя в шапке. Аватар — ссылка сразу в профиль; имя со стрелкой открывает меню аккаунта:
 * разделы кабинета и «Выйти».
 * Это раскрывающийся блок со ссылками, а не role="menu": Tab ходит по пунктам как обычно, Escape закрывает.
 */
export function AccountChip({ user }: { user: Me }) {
  const { name, imageUrl } = useIdentity(user);
  const letters = initials(name.replace(/^@/, '')) || '·';
  const { own, account } = sectionsFor(user.role);
  // Первый раздел кабинета — профиль (у сотрудников — модерация).
  const [profile] = own as [Section, ...Section[]];
  const { leaving, signOut } = useSignOut();
  const [open, setOpen] = useState(false);
  const panelId = useId();
  const rootRef = useRef<HTMLDivElement>(null);
  const buttonRef = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    if (!open) return;
    const onPointer = (event: PointerEvent) => {
      if (!rootRef.current?.contains(event.target as Node)) setOpen(false);
    };
    const onKey = (event: KeyboardEvent) => {
      if (event.key !== 'Escape') return;
      setOpen(false);
      buttonRef.current?.focus();
    };
    document.addEventListener('pointerdown', onPointer);
    document.addEventListener('keydown', onKey);
    return () => {
      document.removeEventListener('pointerdown', onPointer);
      document.removeEventListener('keydown', onKey);
    };
  }, [open]);

  return (
    <div className="account-menu" ref={rootRef}>
      <div className="account-chip" data-open={open || undefined}>
        {/* Короткий путь: аватар сразу ведёт в профиль — как «меню → Профиль». */}
        <Link
          to={profile.to}
          className="account-chip__avatar"
          aria-label={`${profile.label}: ${name}`}
          title={profile.label}
          onClick={() => setOpen(false)}
        >
          {imageUrl ? (
            <img className="account-chip__image" src={imageUrl} alt="" width={32} height={32} />
          ) : (
            <span className="account-chip__image account-chip__letters" aria-hidden="true">
              {letters}
            </span>
          )}
        </Link>
        <button
          ref={buttonRef}
          type="button"
          className="account-chip__toggle"
          aria-label={`Аккаунт: ${name}`}
          aria-expanded={open}
          aria-controls={panelId}
          onClick={() => setOpen((value) => !value)}
        >
          <span className="account-chip__name">{name}</span>
          <ChevronDown className="account-chip__chevron" size={16} strokeWidth={1.75} aria-hidden="true" />
        </button>
      </div>

      <nav id={panelId} className="account-menu__panel" hidden={!open} aria-label="Меню аккаунта">
        {open && (
          <>
            <div className="account-menu__who">
              <span className="account-menu__name">{name}</span>
              <span className="account-menu__email" title={user.email}>
                {user.email}
              </span>
            </div>
            <MenuList sections={own} onPick={() => setOpen(false)} />
            <MenuList sections={account} onPick={() => setOpen(false)} />
            <button
              type="button"
              className="account-menu__link account-menu__logout"
              onClick={() => void signOut()}
              disabled={leaving}
            >
              <LogOut size={16} strokeWidth={1.75} aria-hidden="true" />
              {leaving ? 'Выходим…' : 'Выйти'}
            </button>
          </>
        )}
      </nav>
    </div>
  );
}

function MenuList({ sections, onPick }: { sections: Section[]; onPick: () => void }) {
  return (
    <ul className="account-menu__list">
      {sections.map((section) => {
        const Icon = section.icon;
        return (
          <li key={section.to}>
            <Link to={section.to} className="account-menu__link" onClick={onPick}>
              <Icon size={16} strokeWidth={1.75} aria-hidden="true" />
              {section.label}
            </Link>
          </li>
        );
      })}
    </ul>
  );
}
