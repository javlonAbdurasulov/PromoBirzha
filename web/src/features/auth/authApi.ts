import { api } from '@/shared/api/client';
import type { components } from '@/shared/api/schema';
import type { AuthSession, LegalVersions, LoginResponse, Me, SessionInfo, TwoFactorEnabled, TwoFactorSetup } from '@/shared/api/types';

/** Вызовы API входа и учётной записи. Ошибки приходят как ApiError (см. shared/api/client.ts). */
type Schemas = components['schemas'];

function required<T>(data: T | undefined): T {
  if (data === undefined) {
    throw new Error('Сервер ответил без тела, хотя по контракту оно есть.');
  }
  return data;
}

export const authApi = {
  legalVersions: async (): Promise<LegalVersions> => required((await api.GET('/api/legal/versions')).data),

  register: async (body: Schemas['RegisterRequest']): Promise<void> => {
    await api.POST('/api/auth/register', { body });
  },

  confirmEmail: async (token: string): Promise<void> => {
    await api.POST('/api/auth/confirm-email', { body: { token } });
  },

  confirmEmailChange: async (token: string): Promise<void> => {
    await api.POST('/api/auth/confirm-email-change', { body: { token } });
  },

  changeEmail: async (body: Schemas['ChangeEmailRequest']): Promise<void> => {
    await api.POST('/api/auth/change-email', { body });
  },

  resendConfirmation: async (email: string): Promise<void> => {
    await api.POST('/api/auth/resend-confirmation', { body: { email } });
  },

  login: async (body: Schemas['LoginRequest']): Promise<LoginResponse> =>
    required((await api.POST('/api/auth/login', { body })).data),

  loginSecondFactor: async (body: Schemas['LoginTwoFactorRequest']): Promise<LoginResponse> =>
    required((await api.POST('/api/auth/login/2fa', { body })).data),

  forgotPassword: async (email: string): Promise<void> => {
    await api.POST('/api/auth/forgot-password', { body: { email } });
  },

  resetPassword: async (body: Schemas['ResetPasswordRequest']): Promise<void> => {
    await api.POST('/api/auth/reset-password', { body });
  },

  me: async (): Promise<Me> => required((await api.GET('/api/me')).data),

  sessions: async (): Promise<SessionInfo[]> => required((await api.GET('/api/auth/sessions')).data),

  revokeSession: async (sessionId: string): Promise<void> => {
    await api.DELETE('/api/auth/sessions/{sessionId}', { params: { path: { sessionId } } });
  },

  logoutAll: async (): Promise<void> => {
    await api.POST('/api/auth/logout-all');
  },

  changePassword: async (body: Schemas['ChangePasswordRequest']): Promise<void> => {
    await api.POST('/api/auth/change-password', { body });
  },

  beginTwoFactor: async (password: string): Promise<TwoFactorSetup> =>
    required((await api.POST('/api/auth/2fa/setup', { body: { password } })).data),

  enableTwoFactor: async (code: string): Promise<TwoFactorEnabled> =>
    required((await api.POST('/api/auth/2fa/enable', { body: { code } })).data),

  disableTwoFactor: async (body: Schemas['DisableTwoFactorRequest']): Promise<void> => {
    await api.POST('/api/auth/2fa/disable', { body });
  },

  /** true — доступ есть; 403 приходит как ApiError. Значение нужно TanStack Query: undefined он не принимает. */
  adminAccessCheck: async (): Promise<true> => {
    await api.GET('/api/admin/access-check');
    return true;
  },
};

export type { AuthSession };
