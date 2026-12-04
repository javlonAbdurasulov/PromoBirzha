import type { AccountRole } from '@/shared/api/types';

/** Стартовая страница после входа — своя у каждой роли. */
export function homeFor(role: AccountRole): string {
  switch (role) {
    case 'blogger':
      return '/blogger';
    case 'company':
      return '/company';
    case 'moderator':
    case 'admin':
      return '/admin';
  }
}

export const ROLE_TITLE: Record<AccountRole, string> = {
  blogger: 'Блогер',
  company: 'Компания',
  moderator: 'Модератор',
  admin: 'Администратор',
};
