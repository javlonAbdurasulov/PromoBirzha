import { api } from '@/shared/api/client';
import type { components } from '@/shared/api/schema';
import type { AuthSession, LegalStatus, LegalVersions, LoginResponse, Me, SessionInfo, TwoFactorEnabled, TwoFactorSetup } from '@/shared/api/types';

/** Вызовы API входа и учётной записи. Ошибки приходят как ApiError (см. shared/api/client.ts). */
type Schemas = components['schemas'];

function required<T>(data: T | undefined): T {
  if (data === undefined) {
    throw new Error('Сервер ответил без тела, хотя по контракту оно есть.');
  }
  return data;
}

/** Имя файла из Content-Disposition: сначала filename* (UTF-8), потом filename. */
export function fileNameOf(header: string | null): string {
  const encoded = header?.match(/filename\*=UTF-8''([^;]+)/i)?.[1];
  if (encoded) return decodeURIComponent(encoded.trim());
  const plain = header?.match(/filename="?([^";]+)"?/i)?.[1];
  return plain?.trim() || 'promobirzha-data.json';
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

  legalStatus: async (): Promise<LegalStatus> => required((await api.GET('/api/me/legal')).data),

  acceptLegal: async (body: Schemas['AcceptLegalRequest']): Promise<LegalStatus> =>
    required((await api.POST('/api/me/legal', { body })).data),

  /** Файл с данными аккаунта и имя, которое предложил сервер. */
  exportData: async (): Promise<{ blob: Blob; fileName: string }> => {
    const { data, response } = await api.GET('/api/me/export', { parseAs: 'blob' });
    return { blob: required(data), fileName: fileNameOf(response.headers.get('Content-Disposition')) };
  },

  deleteAccount: async (body: Schemas['DeleteAccountRequest']): Promise<void> => {
    await api.POST('/api/me/delete', { body });
  },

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
