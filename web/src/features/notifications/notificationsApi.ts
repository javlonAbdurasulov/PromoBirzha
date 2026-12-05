import { api } from '@/shared/api/client';
import { required } from '@/shared/api/required';
import type { AuditPage, NotificationSettings, NotificationsPage, TelegramLink, TelegramStatus } from '@/shared/api/types';

export const notificationKeys = {
  all: ['notifications'] as const,
  list: ['notifications', 'list'] as const,
  settings: ['notifications', 'settings'] as const,
  telegram: ['notifications', 'telegram'] as const,
};

/** Фильтры журнала. Даты — дни в формате 2026-12-06, границы включительно. */
export interface AuditFilters {
  action: string;
  from: string;
  to: string;
}

export const auditKeys = {
  list: (filters: AuditFilters) => ['admin', 'audit', filters] as const,
};

/** Начало дня по часам пользователя в ISO: «с 6 декабря» значит с 00:00 этого дня. */
function startOfDay(day: string, plusDays = 0): string {
  const [year, month, date] = day.split('-').map(Number);
  return new Date(year ?? 1970, (month ?? 1) - 1, (date ?? 1) + plusDays).toISOString();
}

export const notificationsApi = {
  /** Последние 30; before — id самого старого из загруженных, чтобы получить более старые. */
  list: async (before: string | null): Promise<NotificationsPage> =>
    required((await api.GET('/api/notifications', { params: { query: before ? { before } : {} } })).data),

  /** ids — отметить эти; null — все. */
  markRead: async (ids: string[] | null): Promise<void> => {
    await api.POST('/api/notifications/read', { body: { ids } });
  },

  settings: async (): Promise<NotificationSettings> => required((await api.GET('/api/notifications/settings')).data),

  saveSettings: async (settings: NotificationSettings): Promise<NotificationSettings> =>
    required((await api.PUT('/api/notifications/settings', { body: settings })).data),

  telegram: async (): Promise<TelegramStatus> => required((await api.GET('/api/notifications/telegram')).data),

  telegramLink: async (): Promise<TelegramLink> => required((await api.POST('/api/notifications/telegram/link')).data),

  unlinkTelegram: async (): Promise<void> => {
    await api.DELETE('/api/notifications/telegram');
  },

  audit: async (filters: AuditFilters, before: string | null): Promise<AuditPage> =>
    required(
      (
        await api.GET('/api/admin/audit', {
          params: {
            query: {
              ...(filters.action && { action: filters.action }),
              ...(filters.from && { from: startOfDay(filters.from) }),
              ...(filters.to && { to: startOfDay(filters.to, 1) }),
              ...(before && { before }),
            },
          },
        })
      ).data,
    ),
};
