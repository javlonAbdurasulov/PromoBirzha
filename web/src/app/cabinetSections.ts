import {
  Bell,
  Building2,
  CalendarDays,
  Database,
  FileText,
  Handshake,
  Heart,
  Megaphone,
  ShieldCheck,
  ShieldHalf,
  TrendingUp,
  UserRound,
  type LucideIcon,
} from 'lucide-react';
import { useState } from 'react';
import { useNavigate } from 'react-router';
import type { AccountRole } from '@/shared/api/types';
import { logout } from '@/shared/auth';
import { confirmLeaveIfUnsaved } from '@/shared/ui';

export interface Section {
  to: string;
  label: string;
  icon: LucideIcon;
  /** Подсвечивать только на самом адресе, а не на вложенных. */
  end?: boolean;
}

/**
 * Разделы кабинета по ролям: сначала то, что видят другие (профиль), потом настройки аккаунта.
 * Один список на боковую панель кабинета и меню аккаунта в шапке — чтобы они не расходились.
 */
export function sectionsFor(role: AccountRole): { own: Section[]; account: Section[] } {
  const account: Section[] = [
    { to: '/account/security', label: 'Безопасность', icon: ShieldCheck },
    { to: '/account/data', label: 'Мои данные', icon: Database },
  ];
  const notifications: Section = { to: '/settings/notifications', label: 'Уведомления', icon: Bell };

  const myBloggers: Section = { to: '/my-bloggers', label: 'Мои блогеры', icon: Heart };

  const offers: Section = { to: '/offers', label: 'Предложения', icon: Handshake };

  switch (role) {
    case 'blogger':
      return {
        own: [
          { to: '/blogger', label: 'Профиль', icon: UserRound, end: true },
          { to: '/blogger/channels', label: 'Площадки и цены', icon: Megaphone },
          { to: '/blogger/calendar', label: 'Свободные даты', icon: CalendarDays },
          { to: '/blogger/stats', label: 'Статистика', icon: TrendingUp },
          offers,
          myBloggers,
        ],
        account: [notifications, ...account],
      };
    case 'company':
      return {
        own: [
          { to: '/company', label: 'Профиль компании', icon: Building2, end: true },
          { to: '/company/requisites', label: 'Реквизиты', icon: FileText },
          offers,
          myBloggers,
        ],
        account: [notifications, ...account],
      };
    case 'moderator':
    case 'admin':
      return { own: [{ to: '/admin', label: 'Модерация', icon: ShieldHalf }], account };
  }
}

/** Выход: сначала уходим на публичную страницу, чтобы защищённая не успела запросить вход с возвратом. */
export function useSignOut() {
  const navigate = useNavigate();
  const [leaving, setLeaving] = useState(false);
  const signOut = async () => {
    // Несохранённая анкета: сначала спросить, иначе правки пропадут вместе с выходом.
    if (!(await confirmLeaveIfUnsaved())) return;
    setLeaving(true);
    void navigate('/', { replace: true });
    await logout();
  };
  return { leaving, signOut };
}
