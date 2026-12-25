import { useQuery } from '@tanstack/react-query';
import { api } from '@/shared/api/client';
import type { components } from '@/shared/api/schema';
import { required } from '@/shared/api/required';
import { CSRF_HEADER } from '@/shared/auth/csrf';

export type StartGoogle = components['schemas']['StartGoogleRequest'];

/** Кнопка Google есть, только если вход настроен на сервере (ADR 0042). */
export function useGoogleEnabled(): boolean {
  const providers = useQuery({
    queryKey: ['auth', 'providers'],
    queryFn: async () => required((await api.GET('/api/auth/providers')).data),
    staleTime: Infinity,
  });
  return providers.data?.google ?? false;
}

/** Уход на страницу Google — отдельной функцией, чтобы тест видел адрес. */
export const browser = { leaveTo: (url: string) => window.location.assign(url) };

/** Сервер запоминает этот вход в cookie и отдаёт адрес Google; обратно человек вернётся на /login или /register. */
export async function startGoogle(body: StartGoogle): Promise<void> {
  const { data } = await api.POST('/api/auth/google/start', { body, headers: { [CSRF_HEADER]: '1' } });
  browser.leaveTo(required(data).url);
}

/** С чем вернулись от Google: ?google=… */
export const GOOGLE_NOTES: Record<string, string> = {
  new: 'Аккаунта с этой почтой Google ещё нет. Выберите, кто вы, примите документы и нажмите «Продолжить с Google» ещё раз.',
  password: 'Google не может подтвердить, что эта почта ваша. Войдите по паролю или зарегистрируйтесь с почтой и паролем.',
  cancelled: 'Вы не завершили вход через Google. Попробуйте ещё раз или войдите по паролю.',
  failed: 'Войти через Google не получилось. Попробуйте ещё раз или войдите по паролю.',
};
